"""Load the frozen price file and build return series. Pure functions, no DB access."""
from __future__ import annotations

import pandas as pd

DEFAULT_EXCLUDE = ()  # no hard-coded symbol: use build_universe() (a general coverage rule + explicit user overrides)


def read_prices(path: str) -> pd.DataFrame:
    """Wide adj_close table: index = date (DatetimeIndex, sorted), columns = symbol."""
    df = pd.read_csv(path, parse_dates=["date"]).set_index("date").sort_index()
    return df


def select_universe(df: pd.DataFrame, exclude=DEFAULT_EXCLUDE, include=None) -> pd.DataFrame:
    cols = [c for c in df.columns if c not in set(exclude)]
    if include is not None:
        cols = [c for c in cols if c in set(include)]
    return df[cols]


def coverage_report(prices: pd.DataFrame, start: str, end: str, tolerance_days: int = 7, min_coverage: float = 0.95) -> pd.DataFrame:
    """General rule for every symbol (existing or newly added): does its price history cover [start, end]?

    covered = first price <= start + tolerance AND last price >= end - tolerance AND >= min_coverage of the window's dates.
    `reason` is a human-readable message that names the dates, so it reads the same for SCB or any stock added later.
    Only availability (dates of non-null prices) is inspected, never the price values.
    """
    s0, e0 = pd.Timestamp(start), pd.Timestamp(end)
    win = prices.loc[(prices.index >= s0 - pd.Timedelta(days=tolerance_days)) & (prices.index <= e0)]
    dates = win.index
    rows = []
    for sym in prices.columns:
        col = prices[sym].dropna()
        if col.empty:
            rows.append((sym, None, None, 0.0, False, "no price history"))
            continue
        first, last = col.index.min(), col.index.max()
        cov = float(win[sym].notna().sum() / max(len(dates), 1))
        problems = []
        if first > s0 + pd.Timedelta(days=tolerance_days):
            problems.append(f"price history starts {first.date()}, after the required start {s0.date()}")
        if last < e0 - pd.Timedelta(days=tolerance_days):
            problems.append(f"price history ends {last.date()}, before the required end {e0.date()}")
        if not problems and cov < min_coverage:
            problems.append(f"only {cov:.0%} of the window has prices")
        rows.append((sym, first.date().isoformat(), last.date().isoformat(), cov, not problems, "; ".join(problems) or "ok"))
    return pd.DataFrame(rows, columns=["symbol", "first", "last", "coverage", "covered", "reason"]).set_index("symbol")


def build_universe(prices: pd.DataFrame, start: str, end: str, *, incomplete_history: str = "exclude",
                   force_include=(), force_exclude=()) -> tuple[list[str], pd.DataFrame]:
    """Apply the coverage rule, then the user's explicit choices. Returns (symbols, report with a `decision` column).

    incomplete_history: "exclude" (default: a symbol that does not cover the window is left out)
                        "enter_when_available" (keep it; the walk-forward engine admits it point-in-time once it has
                         `lookback` days of history - nothing is back-filled)
    force_include / force_exclude: per-symbol user override (e.g. SCB) that wins over the rule; both are recorded.
    """
    if incomplete_history not in ("exclude", "enter_when_available"):
        raise ValueError("incomplete_history must be 'exclude' or 'enter_when_available'")
    rep = coverage_report(prices, start, end)
    keep, decision = [], {}
    for sym, row in rep.iterrows():
        if sym in set(force_exclude):
            decision[sym] = "excluded (user choice)"
        elif sym in set(force_include):
            keep.append(sym); decision[sym] = "included (user choice)" + ("" if row.covered else f"; note: {row.reason}")
        elif row.covered or incomplete_history == "enter_when_available":
            keep.append(sym); decision[sym] = "included" if row.covered else f"included, enters when history allows ({row.reason})"
        else:
            decision[sym] = f"excluded: {row.reason}"
    rep["decision"] = pd.Series(decision)
    return keep, rep


def simple_returns(prices: pd.DataFrame) -> pd.DataFrame:
    """Simple (arithmetic) daily returns p_t / p_{t-1} - 1. First row dropped."""
    return prices.pct_change(fill_method=None).iloc[1:]


def window(df: pd.DataFrame, start: str, end: str) -> pd.DataFrame:
    """Rows with start <= date <= end (inclusive). Callers must pass the locked train end — never read past it."""
    return df.loc[pd.Timestamp(start): pd.Timestamp(end)]


def complete_cases(returns: pd.DataFrame) -> pd.DataFrame:
    """Keep only the dates where every column has a return."""
    return returns.dropna(how="any")


def lag(df: pd.DataFrame | pd.Series, periods: int = 1):
    """Shift forward in time by `periods` rows so a signal/weight known at t is only applied at t+periods."""
    if periods < 0:
        raise ValueError("lag must be >= 0 (a negative lag is look-ahead)")
    return df.shift(periods)
