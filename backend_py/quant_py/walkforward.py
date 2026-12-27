"""Walk-forward simulation with no look-ahead.

Timeline convention (pinned in quant/config/research.json):
- At the close of day t the strategy sees returns up to and including t and picks target weights. With `lag` = L the trade is
  executed at the close of t+L (main spec: L = 1, "data before the trade date"); the new weights earn returns from t+L+1.
  Transaction cost = bps_per_side * traded value, charged at the execution close. The first entry and the kill-rule exit are lagged
  the same way as every other trade.
- Between rebalances weights drift with prices (they are NOT reset daily). Turnover = sum |target - drifted|.
- A name is eligible at a rebalance only if it has `lookback` consecutive finite returns ending at t (point-in-time; a stock
  that lists/gets data late enters when it has enough history, nothing is back-filled).
- Optional kill rule (drawdown from the live peak) and calendar-year loss cap are evaluated at the close of t on the executed NAV;
  the exit to cash is queued like any decision and clears any queued rebalance. Each is an independent input (off by default).
- Cash earns `cash_annual` (same rate as the baselines' cash leg and the Sharpe risk-free rate).
- `live_from`: the first decision is forced on the last trading day <= live_from and nothing is decided before it, but earlier
  prices still feed the lookback. NAV, peak and kill state start fresh at the first execution (used for the one-shot test run).
Metrics start at the first live rebalance (the warm-up before it is flat cash and not reported).
"""
from __future__ import annotations

from dataclasses import dataclass, field

import numpy as np
import pandas as pd

from .loader import simple_returns
from .strategies import STRATEGIES


@dataclass
class KillRule:
    max_drawdown: float | None = None      # e.g. 0.30: go to cash when NAV is 30% below its live peak
    cooldown_days: int = 21                # stay in cash at least this many trading days
    calendar_year_cap: float | None = 0.25 # go to cash for the rest of the calendar year if YTD return <= -cap


@dataclass
class WalkForwardResult:
    nav: pd.Series                         # NAV from the first live rebalance (starts at 1.0)
    daily_return: pd.Series
    turnover: pd.Series                    # traded value / NAV at each trade date (0 otherwise)
    cost: pd.Series                        # fraction of NAV paid in cost
    weights: pd.DataFrame                  # target weights at each trade date (index = date)
    in_cash: pd.Series                     # True while the book is actually in cash (after the lagged exit executes)
    held: pd.DataFrame                     # drifted weights at each live close, after any trade (for risk contribution on any date)
    events: list[str] = field(default_factory=list)


def month_end_dates(index: pd.DatetimeIndex) -> set[pd.Timestamp]:
    s = pd.Series(index, index=index)
    return set(s.groupby([index.year, index.month]).max())


def run_walkforward(prices: pd.DataFrame, strategy: str, *, lookback: int = 252, max_weight: float = 0.20, min_names: int = 5,
                    bps_per_side: float = 20.0, rebalance: str = "month_end", kill: KillRule | None = None,
                    lag: int = 0, strategy_params: dict | None = None, end: str | None = None,
                    live_from: str | None = None, cash_annual: float = 0.0, annualization: int = 252) -> WalkForwardResult:
    """Simulate `strategy` on wide adj-close `prices` (DatetimeIndex sorted, NaN where a symbol has no price).

    `end`: refuse prices after this date (pass the locked window end so a run can never read beyond it).
    `lag`: trading days between a decision (close t) and its execution (close t+lag). Main spec 1; the assignment's shift test uses 2.
    `rebalance`: "month_end" or "daily" (daily is only for the reduction test).
    """
    if end is not None and prices.index.max() > pd.Timestamp(end):
        raise ValueError(f"prices extend past the allowed end {end}: truncate before calling")
    fn = STRATEGIES[strategy]
    params = strategy_params or {}
    rets = simple_returns(prices)
    R = rets.to_numpy(dtype=float)
    dates = rets.index
    n_days, n_assets = R.shape
    cost_rate = bps_per_side / 10_000.0
    cash_daily = (1.0 + cash_annual) ** (1.0 / annualization) - 1.0
    rebal = set(dates) if rebalance == "daily" else month_end_dates(dates)
    first_dec: pd.Timestamp | None = None
    if live_from is not None:
        before = dates[dates <= pd.Timestamp(live_from)]
        if len(before) == 0:
            raise ValueError("live_from is before the first return date")
        first_dec = before[-1]
        rebal = set(rebal) | {first_dec}

    nav, peak = 1.0, 1.0
    h = np.zeros(n_assets)                 # drifted weights as fractions of NAV (cash = 1 - sum)
    live = False
    in_cash = False                        # decision state (blocks new rebalances while de-risked)
    cash_until: pd.Timestamp | None = None
    cooldown_left = 0
    year_start_nav = 1.0
    cur_year = None
    pending: list[tuple[int, np.ndarray]] = []   # (execute_at_index, target)
    out_nav, out_turn, out_cost, out_cash, out_held = [], [], [], [], []
    w_rows, w_index, events = [], [], []

    def execute(i: int, t: pd.Timestamp) -> tuple[float, float]:
        nonlocal pending, live, nav, peak, cur_year, year_start_nav, h
        due = [p for p in pending if p[0] <= i]
        pending = [p for p in pending if p[0] > i]
        if not due:
            return 0.0, 0.0
        target = due[-1][1]
        if not live:
            live, nav, peak, cur_year, year_start_nav = True, 1.0, 1.0, t.year, 1.0
        traded = float(np.abs(target - h).sum())
        cost = cost_rate * traded
        nav *= 1.0 - cost
        if float(h.sum()) < 1e-9 and float(target.sum()) > 1e-9:
            peak = nav                             # re-entry after a cash spell starts a new peak
        h = target.copy()
        w_index.append(t)
        w_rows.append(target)
        return traded, cost

    for i, t in enumerate(dates):
        if live:
            if t.year != cur_year:
                year_start_nav, cur_year = nav, t.year   # NAV at the previous calendar year's last close
            r = np.nan_to_num(R[i], nan=0.0)
            port_ret = float(h @ r) + (1.0 - float(h.sum())) * cash_daily
            nav *= 1.0 + port_ret
            h = h * (1.0 + r) / (1.0 + port_ret)
            peak = max(peak, nav)

        traded, cost = execute(i, t)              # decisions taken earlier whose lag has elapsed

        decided = False
        # 1) forced de-risking, decided at close t on the executed NAV
        if live and not in_cash and kill is not None:
            dd_hit = kill.max_drawdown is not None and nav / peak - 1.0 <= -kill.max_drawdown
            yr_hit = kill.calendar_year_cap is not None and nav / year_start_nav - 1.0 <= -kill.calendar_year_cap
            if dd_hit or yr_hit:
                pending = []                      # a queued rebalance must not override the exit
                pending.append((i + lag, np.zeros(n_assets)))
                in_cash, cooldown_left, decided = True, kill.cooldown_days, True
                cash_until = pd.Timestamp(year=t.year + 1, month=1, day=1) if yr_hit else None
                events.append(f"{t.date()} {'calendar-year cap' if yr_hit else 'drawdown'} -> cash")
        elif in_cash:
            cooldown_left -= 1
        # 2) scheduled rebalance decision
        can_trade = (not in_cash) or (cooldown_left <= 0 and (cash_until is None or t >= cash_until))
        allowed = first_dec is None or t >= first_dec
        if not decided and t in rebal and can_trade and allowed and i - lookback + 1 >= 0:
            block = R[i - lookback + 1: i + 1]
            ok = np.isfinite(block).all(axis=0)
            if ok.sum() >= min_names:
                target = np.zeros(n_assets)
                target[ok] = fn(block[:, ok], max_weight, **params)
                pending.append((i + lag, target))
                if in_cash:
                    in_cash, cash_until = False, None
                    events.append(f"{t.date()} re-enter")
        if lag == 0:
            tr2, c2 = execute(i, t)
            traded += tr2; cost += c2
        if live:
            out_nav.append(nav); out_turn.append(traded); out_cost.append(cost)
            out_cash.append(float(h.sum()) < 1e-9); out_held.append(h.copy())

    live_dates = dates[len(dates) - len(out_nav):]
    nav_s = pd.Series(out_nav, index=live_dates)
    return WalkForwardResult(
        nav=nav_s, daily_return=nav_s.pct_change().fillna(nav_s.iloc[0] - 1.0) if len(nav_s) else nav_s,
        turnover=pd.Series(out_turn, index=live_dates), cost=pd.Series(out_cost, index=live_dates),
        weights=pd.DataFrame(w_rows, index=w_index, columns=prices.columns), in_cash=pd.Series(out_cash, index=live_dates),
        held=pd.DataFrame(out_held, index=live_dates, columns=prices.columns), events=events)
