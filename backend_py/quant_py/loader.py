"""Load the frozen price file and build return series. Pure functions, no DB access."""
from __future__ import annotations

import pandas as pd

DEFAULT_EXCLUDE = ("SCB.BK",)  # universe decision is the user's; excluded by default until locked


def read_prices(path: str) -> pd.DataFrame:
    """Wide adj_close table: index = date (DatetimeIndex, sorted), columns = symbol."""
    df = pd.read_csv(path, parse_dates=["date"]).set_index("date").sort_index()
    return df


def select_universe(df: pd.DataFrame, exclude=DEFAULT_EXCLUDE, include=None) -> pd.DataFrame:
    cols = [c for c in df.columns if c not in set(exclude)]
    if include is not None:
        cols = [c for c in cols if c in set(include)]
    return df[cols]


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
