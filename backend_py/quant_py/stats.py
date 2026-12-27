"""Performance statistics on a daily simple-return series. Pinned conventions: 252 days/year, sample std (ddof=1),
Sharpe on per-period excess return (annual risk-free divided by 252)."""
from __future__ import annotations

import numpy as np
import pandas as pd

from .methods import historical_var_es

DAYS = 252


def summarize(r: pd.Series, turnover: pd.Series | None = None, rf_annual: float = 0.0, alpha: float = 0.95) -> dict:
    r = r.dropna()
    wealth = (1.0 + r).cumprod()
    years = len(r) / DAYS
    ex = r - rf_annual / DAYS
    var, es = historical_var_es(r.to_numpy(), alpha)
    out = {
        "days": len(r),
        "final_nav": float(wealth.iloc[-1]),
        "cagr": float(wealth.iloc[-1] ** (1.0 / years) - 1.0) if years > 0 else float("nan"),
        "ann_vol": float(r.std(ddof=1) * np.sqrt(DAYS)),
        "sharpe": float(ex.mean() / r.std(ddof=1) * np.sqrt(DAYS)),
        "max_drawdown": float((wealth / wealth.cummax() - 1.0).min()),
        "var95_daily": var,
        "es95_daily": es,
    }
    cal = (1.0 + r).groupby(r.index.year).prod() - 1.0
    out["worst_calendar_year"] = float(cal.min())
    if turnover is not None:
        out["turnover_per_year"] = float(turnover.sum() / years) if years > 0 else float("nan")
    return out


# ---- assignment extras ---------------------------------------------------------------------------------------------

def calendar_year_returns(r: pd.Series) -> pd.DataFrame:
    """Return per calendar year of a daily-return series, with the number of trading days so partial years are visible."""
    g = (1.0 + r.dropna()).groupby(r.dropna().index.year)
    return pd.DataFrame({"return": g.prod() - 1.0, "days": g.size()})


def count_cap_breaches(r: pd.Series, cap: float = 0.25) -> dict:
    """Years whose calendar-year return is <= -cap. `partial` years (< 200 trading days) are reported separately, never dropped."""
    t = calendar_year_returns(r)
    hit = t[t["return"] <= -cap]
    return {"breach_years": [int(y) for y in hit.index], "n_breach": int(len(hit)), "n_years": int(len(t)),
            "partial_years": [int(y) for y in t.index[t["days"] < 200]]}


def risk_contribution(weights: np.ndarray, window_returns: np.ndarray) -> np.ndarray:
    """Percent risk contribution RC_i = w_i (Sigma w)_i / (w' Sigma w), Sigma = sample covariance of `window_returns`
    (T x n, simple daily returns). Sums to 1. Names with zero weight get 0."""
    cov = np.cov(window_returns, rowvar=False, ddof=1)
    cov = np.atleast_2d(cov)
    mc = cov @ weights
    var = float(weights @ mc)
    return weights * mc / var if var > 0 else np.zeros_like(weights)


def tracking_error(r: pd.Series, bench: pd.Series) -> float:
    """Annualised std of the daily active return r - bench (aligned dates)."""
    d = (r - bench).dropna()
    return float(d.std(ddof=1) * np.sqrt(DAYS))


def deflated_sharpe(sr_daily: float, n_obs: int, skew: float, kurt: float, trial_srs_daily: list[float]) -> dict:
    """Bailey & Lopez de Prado Deflated Sharpe Ratio. All Sharpe values are PER-PERIOD (daily), `kurt` is NON-excess kurtosis
    (normal = 3). The expected maximum Sharpe over N independent trials is
        SR0 = sqrt(V) * ((1 - g) * Phi^-1(1 - 1/N) + g * Phi^-1(1 - 1/(N e))),  g = Euler-Mascheroni, V = variance of trial Sharpes.
    DSR = Phi( (SR - SR0) * sqrt(n - 1) / sqrt(1 - skew*SR + (kurt - 1)/4 * SR^2) ).  N = 1 gives SR0 = 0 (plain PSR vs 0)."""
    from scipy.stats import norm
    n_trials = max(1, len(trial_srs_daily))
    v = float(np.var(trial_srs_daily, ddof=1)) if n_trials > 1 else 0.0
    g = 0.5772156649015329
    sr0 = 0.0 if n_trials == 1 else float(np.sqrt(v) * ((1 - g) * norm.ppf(1 - 1.0 / n_trials)
                                                       + g * norm.ppf(1 - 1.0 / (n_trials * np.e))))
    denom = 1.0 - skew * sr_daily + (kurt - 1.0) / 4.0 * sr_daily ** 2
    z = (sr_daily - sr0) * np.sqrt(n_obs - 1) / np.sqrt(denom) if denom > 0 else float("nan")
    return {"dsr": float(norm.cdf(z)), "sr0_daily": sr0, "n_trials": n_trials, "var_trial_sr": v}


def with_cost(gross: pd.Series, turnover: pd.Series, bps_per_side: float) -> pd.Series:
    """NAV path for a given cost level, rebuilt from the gross daily return and turnover (valid for runs whose weights do not
    depend on cost, i.e. no kill overlay): nav_t = nav_{t-1} * (1 + g_t) * (1 - c * turnover_t)."""
    c = bps_per_side / 10_000.0
    return ((1.0 + gross) * (1.0 - c * turnover)).cumprod()


def gross_from_net(net: pd.Series, turnover: pd.Series, bps_per_side: float) -> pd.Series:
    c = bps_per_side / 10_000.0
    return (1.0 + net) / (1.0 - c * turnover) - 1.0


def breakeven_bps(gross_a: pd.Series, turn_a: pd.Series, final_target: float | None = None,
                  gross_b: pd.Series | None = None, turn_b: pd.Series | None = None, hi: float = 2000.0) -> float | None:
    """Cost (bps per side) at which A's final NAV equals either a fixed `final_target` (a baseline at its own cost) or B's final NAV
    when B pays the same cost. Returns None when A already loses at zero cost ("no positive break-even")."""
    from scipy.optimize import brentq

    def gap(b: float) -> float:
        a = float(with_cost(gross_a, turn_a, b).iloc[-1])
        t = final_target if gross_b is None else float(with_cost(gross_b, turn_b, b).iloc[-1])
        return a - t

    if gap(0.0) <= 0:
        return None
    if gap(hi) > 0:
        return float("inf")
    return float(brentq(gap, 0.0, hi, xtol=1e-6))
