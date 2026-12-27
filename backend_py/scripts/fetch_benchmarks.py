"""Download the investable benchmark TDEX.BK (ThaiDEX SET50 ETF) from Yahoo Finance into quant/data/benchmark.csv (adjusted
close, dividends included), aligned to the trading dates of quant/data/prices.csv, and write its own sha256 manifest
(prices.csv is left untouched). Public market data only. Usage: python backend_py/scripts/fetch_benchmarks.py

Rejected as a bond proxy: ABFTH.BK (ABF Thailand Bond Index Fund) - its Yahoo price changes on only ~4% of trading days
(thin trading, jumps up to 7%), so it is not a usable continuous price series.
"""
from __future__ import annotations

import datetime as dt
import hashlib
import json
import urllib.request
from pathlib import Path

import pandas as pd

ROOT = Path(__file__).resolve().parents[2]
SYMBOLS = {"TDEX.BK": "equity benchmark (SET50 ETF)"}


def fetch(sym: str, start: str, end: str) -> pd.Series:
    t = lambda s: int(dt.datetime.fromisoformat(s).replace(tzinfo=dt.timezone.utc).timestamp())
    url = (f"https://query1.finance.yahoo.com/v8/finance/chart/{sym}?period1={t(start)}&period2={t(end)}"
           "&interval=1d&events=div%2Csplit")
    req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
    res = json.load(urllib.request.urlopen(req, timeout=30))["chart"]["result"][0]
    adj = res["indicators"]["adjclose"][0]["adjclose"]
    idx = [dt.datetime.fromtimestamp(x, dt.timezone(dt.timedelta(hours=7))).date() for x in res["timestamp"]]
    return pd.Series(adj, index=pd.DatetimeIndex(idx), name=sym, dtype=float).dropna()


def main() -> None:
    prices = pd.read_csv(ROOT / "quant/data/prices.csv", parse_dates=["date"]).set_index("date")
    first, last = prices.index.min(), prices.index.max()
    cols = {s: fetch(s, (first - pd.Timedelta(days=5)).strftime("%Y-%m-%d"), (last + pd.Timedelta(days=5)).strftime("%Y-%m-%d")) for s in SYMBOLS}
    df = pd.DataFrame(cols).reindex(prices.index)
    print("missing dates vs prices.csv:", df.isna().sum().to_dict())
    df.index.name = "date"
    out = ROOT / "quant/data/benchmark.csv"
    df.round(6).to_csv(out, lineterminator="\n")
    digest = hashlib.sha256(out.read_bytes()).hexdigest()
    (ROOT / "quant/data/BENCHMARK_MANIFEST.sha256").write_text(f"{digest}  benchmark.csv\n", encoding="utf-8")
    print("wrote", out.relative_to(ROOT), digest[:12], "rows", len(df))


if __name__ == "__main__":
    main()
