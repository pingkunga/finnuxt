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
