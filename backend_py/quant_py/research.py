"""Research pipeline shared by run_train.py and run_test_once.py (so train, the fake-split rehearsal and the real test run use
IDENTICAL code). Nothing here reads a window by itself: callers pass `end` (the window end) and `live_from`.

Outputs per stage (all labelled with the stage name): metrics table, calendar-year table with 25% cap breaches, risk contribution
at the start and at the deepest drawdown, tracking error vs the best baseline, 2x cost, break-even cost, look-ahead shift test,
Deflated Sharpe, NAV and weights charts.
"""
from __future__ import annotations

import hashlib
import json
from pathlib import Path

import numpy as np
import pandas as pd

from .baselines import load_baseline_prices, run_fixed_mix
from .loader import read_prices, simple_returns
from .stats import (breakeven_bps, calendar_year_returns, count_cap_breaches, deflated_sharpe, gross_from_net, risk_contribution,
                    summarize, tracking_error, with_cost)
from .walkforward import KillRule, run_walkforward

BASELINE_ORDER = ["tdex_gold_60_40", "tdex_cash_60_40", "tdex_hold"]


def sha256(path: Path) -> str:
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


APPROVAL_KEYS = ("thesis_confirmed_by_user", "limits_approved_by_user")


def config_pin(cfg: dict) -> str:
    """Hash of the pinned research config, ignoring the two approval flags the owner flips by hand."""
    body = {k: v for k, v in cfg.items() if k not in APPROVAL_KEYS}
    return hashlib.sha256(json.dumps(body, sort_keys=True, ensure_ascii=False).encode("utf8")).hexdigest()


def verify_manifests(root: Path) -> dict[str, str]:
    """Check every pinned data file against its manifest; raise on mismatch. Returns {file: sha}."""
    d = Path(root) / "quant" / "data"
    out = {}
    for man in ("MANIFEST.sha256", "BENCHMARK_MANIFEST.sha256", "GOLD_MANIFEST.sha256"):
        for line in (d / man).read_text(encoding="utf8").splitlines():
            if not line.strip():
                continue
            want, name = line.split(None, 1)
            got = sha256(d / name.strip())
            if got != want:
                raise RuntimeError(f"data file {name.strip()} does not match {man}")
            out[name.strip()] = got
    return out


def load_prices(cfg: dict, root: Path, end: str, universe: list[str]) -> pd.DataFrame:
    p = read_prices(str(Path(root) / cfg["universe"]["prices_file"])).loc[: pd.Timestamp(end)]
    return p[universe]


def run_stage(cfg: dict, root: Path, universe: list[str], *, end: str, live_from: str | None, bps: float, lag: int,
              kill_mdd: float | None, shift_lag: int | None = None) -> dict:
    """Run every strategy raw (no overlay) and with the overlay (drawdown rule + 25% calendar-year cap), the baselines, and
    optionally the shift-test lag. Everything starts at the same first execution date."""
    wf, uni = cfg["walkforward"], cfg["universe"]
    prices = load_prices(cfg, root, end, universe)
    rf, ann = cfg["risk_free_annual"], cfg["annualization_days"]
    cap = cfg["risk_limits"]["calendar_year_loss_cap"]
    cool = cfg["risk_limits"]["kill_rule"]["cooldown_trading_days"]
    common = dict(lookback=wf["lookback_days"], max_weight=uni["max_weight"], min_names=uni["min_names"], bps_per_side=bps,
                  live_from=live_from, cash_annual=rf, annualization=ann, end=end)
    out: dict = {"raw": {}, "overlay": {}, "shift": {}, "baseline": {}, "prices": prices}
    overlay = KillRule(max_drawdown=kill_mdd, cooldown_days=cool, calendar_year_cap=cap)
    for name, params in cfg["strategies"].items():
        sp = {k: v for k, v in params.items() if k != "base"}
        out["raw"][name] = run_walkforward(prices, name, lag=lag, kill=None, strategy_params=sp, **common)
        out["overlay"][name] = run_walkforward(prices, name, lag=lag, kill=overlay, strategy_params=sp, **common)
        if shift_lag is not None:
            out["shift"][name] = run_walkforward(prices, name, lag=shift_lag, kill=None, strategy_params=sp, **common)
    start = out["raw"]["equal"].nav.index[0]
    bpx = load_baseline_prices(cfg, root, prices.index)
    for bname in BASELINE_ORDER:
        out["baseline"][bname] = run_fixed_mix(bpx, cfg["baselines"]["list"][bname], start=start, bps_per_side=bps, end=end)
    out["start"] = start
    out["bpx"] = bpx
    return out


def metrics_table(stage: dict, cfg: dict) -> pd.DataFrame:
    rf, a = cfg["risk_free_annual"], cfg["risk_limits"]["var_es_alpha"]
    cap = cfg["risk_limits"]["calendar_year_loss_cap"]
    rows = []

    def add(label, kind, res):
        st = summarize(res.daily_return, res.turnover, rf, a)
        b = count_cap_breaches(res.daily_return, cap)
        st.update(name=label, kind=kind, cap_breach_years=b["n_breach"], years=b["n_years"],
                  days_in_cash=int(res.in_cash.sum()) if len(res.in_cash) else 0)
        rows.append(st)

    for n, r in stage["raw"].items():
        add(n, "strategy", r)
    for n, r in stage["overlay"].items():
        add(n + "+overlay", "strategy+overlay", r)
    for n, r in stage["baseline"].items():
        add(n, "baseline", r)
    return pd.DataFrame(rows).set_index("name")[
        ["kind", "days", "cagr", "ann_vol", "sharpe", "max_drawdown", "var95_daily", "es95_daily", "turnover_per_year",
         "worst_calendar_year", "cap_breach_years", "years", "days_in_cash"]]


def calendar_table(stage: dict) -> pd.DataFrame:
    cols = {}
    for n, r in stage["raw"].items():
        cols[n] = calendar_year_returns(r.daily_return)["return"]
    for n, r in stage["overlay"].items():
        cols[n + "+overlay"] = calendar_year_returns(r.daily_return)["return"]
    for n, r in stage["baseline"].items():
        cols[n] = calendar_year_returns(r.daily_return)["return"]
    t = pd.DataFrame(cols)
    ref = stage["raw"]["equal"].daily_return
    t.insert(0, "days", ref.groupby(ref.index.year).size())
    return t


def risk_contribution_table(stage: dict, name: str = "erc") -> pd.DataFrame:
    """Weights vs risk contribution of strategy `name` (raw run) at its first execution date and at its deepest-drawdown date.
    Covariance = the 252 returns ending that date, same window the strategy itself used."""
    res = stage["raw"][name]
    prices = stage["prices"]
    rets = simple_returns(prices)
    dd = res.nav / res.nav.cummax() - 1.0
    dates = {"start": res.nav.index[0], "deepest_drawdown": dd.idxmin()}
    frames = []
    for label, d in dates.items():
        w = res.held.loc[d].to_numpy()
        i = rets.index.get_loc(d)
        win = rets.iloc[i - 251: i + 1].to_numpy()
        ok = np.isfinite(win).all(axis=0) & (w > 0)
        rc = np.zeros(len(w))
        if ok.sum() >= 2:
            rc[ok] = risk_contribution(w[ok] / w[ok].sum(), win[:, ok])
        frames.append(pd.DataFrame({"weight": w, "risk_contribution": rc}, index=res.held.columns)
                      .assign(date=str(d.date()), when=label))
    return pd.concat(frames)


def dsr_table(stage: dict, cfg: dict, trial_srs_daily: list[float]) -> pd.DataFrame:
    from scipy.stats import kurtosis, skew
    rf = cfg["risk_free_annual"] / cfg["annualization_days"]
    rows = []
    for n, r in stage["raw"].items():
        x = r.daily_return.dropna()
        sr = float((x - rf).mean() / x.std(ddof=1))
        d = deflated_sharpe(sr, len(x), float(skew(x)), float(kurtosis(x, fisher=False)), trial_srs_daily)
        d.update(name=n, sharpe_daily=sr, sharpe_annual=sr * np.sqrt(cfg["annualization_days"]), n_obs=len(x))
        rows.append(d)
    return pd.DataFrame(rows).set_index("name")


def cost_tables(stage: dict, cfg: dict, bps: float, best_baseline: str) -> pd.DataFrame:
    """Final NAV at 1x and 2x cost and the break-even cost (bps per side) vs equal weight and vs the best baseline.
    Uses raw runs only: their weights do not depend on cost, so NAV is rebuilt exactly from gross return and turnover."""
    mult = cfg["costs"]["stress_multiplier"]
    g, t = {}, {}
    for n, r in stage["raw"].items():
        g[n], t[n] = gross_from_net(r.daily_return, r.turnover, bps), r.turnover
    base_final = float(stage["baseline"][best_baseline].nav.iloc[-1])
    rows = []
    for n in g:
        be_eq = None if n == "equal" else breakeven_bps(g[n], t[n], gross_b=g["equal"], turn_b=t["equal"])
        rows.append({"name": n, "final_nav_1x": float(with_cost(g[n], t[n], bps).iloc[-1]),
                     f"final_nav_{mult}x": float(with_cost(g[n], t[n], bps * mult).iloc[-1]),
                     "final_nav_zero_cost": float(with_cost(g[n], t[n], 0.0).iloc[-1]),
                     "breakeven_bps_vs_equal": be_eq,
                     "breakeven_bps_vs_best_baseline": breakeven_bps(g[n], t[n], final_target=base_final)})
    return pd.DataFrame(rows).set_index("name")


def shift_table(stage: dict, cfg: dict) -> pd.DataFrame:
    rf, a = cfg["risk_free_annual"], cfg["risk_limits"]["var_es_alpha"]
    rows = []
    for n, r in stage["shift"].items():
        s0 = summarize(stage["raw"][n].daily_return, stage["raw"][n].turnover, rf, a)
        s1 = summarize(r.daily_return, r.turnover, rf, a)
        rows.append({"name": n, "sharpe_main": s0["sharpe"], "sharpe_shifted": s1["sharpe"], "cagr_main": s0["cagr"],
                     "cagr_shifted": s1["cagr"], "mdd_main": s0["max_drawdown"], "mdd_shifted": s1["max_drawdown"]})
    return pd.DataFrame(rows).set_index("name")


def tracking_table(stage: dict, best_baseline: str) -> pd.DataFrame:
    b = stage["baseline"][best_baseline].daily_return
    rows = [{"name": n, "tracking_error_vs_" + best_baseline: tracking_error(r.daily_return, b)} for n, r in stage["raw"].items()]
    rows += [{"name": n + "+overlay", "tracking_error_vs_" + best_baseline: tracking_error(r.daily_return, b)}
             for n, r in stage["overlay"].items()]
    return pd.DataFrame(rows).set_index("name")


def read_trial_srs(trials_path: Path, annualization: int = 252) -> list[float]:
    """Daily Sharpe of every distinct trial ever logged (deduped on strategy, bps, kill_dd, lag, variant, window)."""
    seen, out = {}, []
    p = Path(trials_path)
    if not p.exists():
        return out
    for line in p.read_text(encoding="utf8").splitlines():
        if not line.strip():
            continue
        d = json.loads(line)
        if "sharpe" not in d or d.get("strategy") is None:
            continue
        key = (d["strategy"], d.get("bps"), d.get("kill_dd"), d.get("lag", 0), d.get("variant", "raw"), d.get("window"))
        seen[key] = d["sharpe"]                       # a re-run overwrites a crashed/duplicate line
    return [s / np.sqrt(annualization) for s in seen.values() if np.isfinite(s)]


def charts(stage: dict, out_dir: Path, label: str, primary: str = "erc") -> None:
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt

    out_dir.mkdir(parents=True, exist_ok=True)
    w = stage["raw"][primary].held
    fig, ax = plt.subplots(figsize=(11, 4.5))
    w.plot.area(ax=ax, linewidth=0, legend=False, colormap="tab20")
    ax.set_title(f"{label}: {primary} held weights over time"); ax.set_ylim(0, 1); ax.set_ylabel("weight")
    ax.legend(ncol=5, fontsize=6, loc="upper center", bbox_to_anchor=(0.5, -0.12))
    fig.tight_layout(); fig.savefig(out_dir / "weights_over_time.png", dpi=130); plt.close(fig)
    fig, ax = plt.subplots(figsize=(11, 4.5))
    for n, r in stage["raw"].items():
        ax.plot(r.nav, label=n, lw=1.2)
    for n, r in stage["baseline"].items():
        ax.plot(r.nav, label="BASE " + n, lw=1.6, ls="--")
    ax.set_title(f"{label}: NAV (after costs)"); ax.legend(fontsize=7, ncol=2); ax.grid(alpha=0.3)
    fig.tight_layout(); fig.savefig(out_dir / "nav.png", dpi=130); plt.close(fig)
