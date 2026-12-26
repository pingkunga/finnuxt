"""Descriptive risk measures. Conventions (keep identical across C#/MathNet/Python):
- returns are simple daily returns; ANNUALIZATION = 252 trading days
- volatility uses the sample standard deviation (ddof=1)
- portfolio return = fixed weights, rebalanced daily (descriptive only)
Historical VaR/ES and ERC are intentionally NOT here (candidate self-written methods — the user's work).
"""
from __future__ import annotations

import numpy as np
import pandas as pd

ANNUALIZATION = 252


def portfolio_returns(returns: pd.DataFrame, weights: pd.Series) -> pd.Series:
    w = weights.reindex(returns.columns)
    if w.isna().any():
        raise ValueError(f"missing weights for: {list(w.index[w.isna()])}")
    if not np.isclose(w.sum(), 1.0):
        raise ValueError("weights must sum to 1")
    return returns.mul(w, axis=1).sum(axis=1)


def ann_vol(r: pd.Series | pd.DataFrame, ddof: int = 1):
    return r.std(ddof=ddof) * np.sqrt(ANNUALIZATION)


def max_drawdown(r: pd.Series) -> float:
    """Most negative peak-to-trough change of the compounded wealth curve (starting from 1)."""
    wealth = (1.0 + r).cumprod()
    wealth = pd.concat([pd.Series([1.0]), wealth.reset_index(drop=True)], ignore_index=True)
    return float((wealth / wealth.cummax() - 1.0).min())


def risk_contribution(returns: pd.DataFrame, weights: pd.Series, ddof: int = 1) -> pd.Series:
    """Fraction of portfolio variance contributed by each asset: w_i * (Σw)_i / (w'Σw). Sums to 1."""
    w = weights.reindex(returns.columns).to_numpy()
    cov = returns.cov(ddof=ddof).to_numpy()
    marginal = cov @ w
    total = float(w @ marginal)
    return pd.Series(w * marginal / total, index=returns.columns)


def effective_bets(contrib: pd.Series) -> float:
    """1 / sum(c_i^2) of the risk-contribution fractions (equals N for perfectly even risk)."""
    return float(1.0 / np.sum(np.square(contrib.to_numpy())))


def calendar_year_returns(r: pd.Series) -> pd.DataFrame:
    """Compounded return per calendar year, with the number of observations (partial years have fewer)."""
    g = r.groupby(r.index.year)
    return pd.DataFrame({"return": g.apply(lambda x: float((1 + x).prod() - 1)), "days": g.size()})
