"""DESCRIPTIVE risk of the real holdings over a training window. Not a backtest, not a fair baseline:
today's weights are applied backwards (look-ahead). Reads nothing after --train-end.
Usage:  python backend_py/scripts/describe_portfolio.py --train-start 2021-11-01 --train-end 2024-10-31 [--include-scb]"""
from __future__ import annotations

import argparse
import sys
from pathlib import Path

import pandas as pd

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "backend_py"))
from quant_py import loader, methods, metrics  # noqa: E402


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--prices", default=str(ROOT / "quant" / "data" / "prices.csv"))
    ap.add_argument("--holdings", default=str(ROOT / "quant" / "config" / "holdings.local.csv"))
    ap.add_argument("--train-start", required=True)
    ap.add_argument("--train-end", required=True)
    ap.add_argument("--include-scb", action="store_true")
    a = ap.parse_args()

    prices = loader.read_prices(a.prices)
    exclude = () if a.include_scb else ("SCB.BK",)   # descriptive script keeps its historical default; research uses build_universe()
    prices = loader.window(loader.select_universe(prices, exclude=exclude), a.train_start, a.train_end)
    rets = loader.complete_cases(loader.simple_returns(prices))

    hold = pd.read_csv(a.holdings).set_index("ticker")["weight_pct"] / 100.0
    hold = hold.reindex(rets.columns).dropna()
    if hold.empty:
        raise SystemExit("no overlap between holdings and the universe")
    w = hold / hold.sum()  # renormalise to the tickers in the universe
    rets = rets[w.index]

    eq = pd.Series(1.0 / len(w), index=w.index)
    rc = metrics.risk_contribution(rets, w)
    rc_eq = metrics.risk_contribution(rets, eq)
    tbl = pd.DataFrame({"weight_%": 100 * w, "riskcontrib_%": 100 * rc, "equal_w_riskcontrib_%": 100 * rc_eq,
                        "ann_vol_%": 100 * metrics.ann_vol(rets)}).sort_values("weight_%", ascending=False)

    print("DESCRIPTIVE ONLY — not a fair baseline (today's weights applied backwards; look-ahead).")
    print(f"window {a.train_start}..{a.train_end} | days {len(rets)} | assets {len(w)} | SCB {'in' if a.include_scb else 'out'}")
    print(tbl.round(2).to_string())
    for name, wt, c in (("holdings", w, rc), ("equal-weight", eq, rc_eq)):
        pr = metrics.portfolio_returns(rets, wt)
        var, es = methods.historical_var_es(pr.to_numpy(), 0.95)
        print(f"{name}: daily VaR95 {100 * var:.2f}% | ES95 {100 * es:.2f}%")
        print(f"{name}: ann vol {100 * metrics.ann_vol(pr):.1f}% | max drawdown {100 * metrics.max_drawdown(pr):.1f}% "
              f"| effective bets {metrics.effective_bets(c):.1f}/{len(w)}")
    print("calendar-year returns (holdings, %):")
    print((100 * metrics.calendar_year_returns(metrics.portfolio_returns(rets, w))["return"]).round(1).to_string())


if __name__ == "__main__":
    main()
