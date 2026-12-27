"""Baselines for the walk-forward comparison: fixed-mix portfolios (60/40, buy-and-hold index) on the same timeline.

Same convention as walkforward.py: decide and trade at the close of the start date, new weights earn from t+1, weights drift
between month-end rebalances, cost = bps_per_side * sum|target - drifted| charged at the trade close.
The cash leg is a synthetic asset that earns `cash_annual` per year (constant, compounding daily over 252 days).
"""
from __future__ import annotations

import numpy as np
import pandas as pd

from .loader import simple_returns
from .walkforward import WalkForwardResult, month_end_dates

CASH = "CASH"


def with_cash(prices: pd.DataFrame, cash_annual: float, annualization: int = 252) -> pd.DataFrame:
    """Append a CASH column compounding at `cash_annual` per year."""
    out = prices.copy()
    out[CASH] = (1.0 + cash_annual) ** (np.arange(len(prices)) / annualization)
    return out


def run_fixed_mix(prices: pd.DataFrame, weights: dict[str, float], *, start: pd.Timestamp, bps_per_side: float,
                  rebalance: str = "month_end", end: str | None = None) -> WalkForwardResult:
    """Fixed target `weights` (must sum to 1), first traded at the close of `start`, then rebalanced at each month end."""
    if end is not None and prices.index.max() > pd.Timestamp(end):
        raise ValueError(f"prices extend past the allowed end {end}: truncate before calling")
    if abs(sum(weights.values()) - 1.0) > 1e-12:
        raise ValueError("weights must sum to 1")
    cols = list(weights)
    px = prices[cols]
    if px.loc[start:].isna().any().any():
        raise ValueError("baseline legs need a price on every date from start")
    rets = simple_returns(px).loc[start:]
    R = rets.to_numpy(dtype=float)
    dates = rets.index
    target = np.array([weights[c] for c in cols])
    rebal = set(dates) if rebalance == "daily" else month_end_dates(dates)
    cost_rate = bps_per_side / 10_000.0

    nav, h = 1.0, np.zeros(len(cols))
    out_nav, out_turn, out_cost, out_held = [], [], [], []
    for i, t in enumerate(dates):
        traded = cost = 0.0
        if i > 0:
            r = R[i]
            port = float(h @ r)
            nav *= 1.0 + port
            h = h * (1.0 + r) / (1.0 + port)
        if i == 0 or t in rebal:
            traded = float(np.abs(target - h).sum())
            cost = cost_rate * traded
            nav *= 1.0 - cost
            h = target.copy()
        out_nav.append(nav); out_turn.append(traded); out_cost.append(cost); out_held.append(h.copy())
    nav_s = pd.Series(out_nav, index=dates)
    return WalkForwardResult(
        nav=nav_s, daily_return=nav_s.pct_change().fillna(nav_s.iloc[0] - 1.0),
        turnover=pd.Series(out_turn, index=dates), cost=pd.Series(out_cost, index=dates),
        weights=pd.DataFrame([target], index=[dates[0]], columns=cols), in_cash=pd.Series(False, index=dates),
        held=pd.DataFrame(out_held, index=dates, columns=cols))


def load_baseline_prices(cfg: dict, root, index: pd.DatetimeIndex) -> pd.DataFrame:
    """TDEX.BK, GOLD_TH and CASH aligned to `index` (the equity trading dates). Gaps are carried forward, never back-filled."""
    from pathlib import Path
    root = Path(root)
    bm, gd = cfg["benchmark"], cfg["gold"]
    tdex = pd.read_csv(root / bm["file"], parse_dates=["date"]).set_index("date")[bm["symbol"]]
    gold = pd.read_csv(root / gd["file"], parse_dates=["date"]).set_index("date")["close"].rename("GOLD_TH")
    out = pd.concat([tdex, gold], axis=1).sort_index()
    out = out.reindex(out.index.union(index)).ffill().reindex(index)
    return with_cash(out, cfg["baselines"]["cash_annual"], cfg["annualization_days"])
