"""Weights (%) of the real stock holdings from ORIGINAL position rows (note not like 'backfill%'), as of a date.
Writes ticker + weight_pct only (no amounts) to quant/config/holdings.local.csv (git-ignored).
Usage:  python backend_py/scripts/export_holdings.py --as-of 2026-10-16"""
from __future__ import annotations

import argparse
import csv
import re
from pathlib import Path

import _db

ROOT = Path(__file__).resolve().parents[2]


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--as-of", required=True)
    ap.add_argument("--container", default=_db.DEFAULT_CONTAINER)
    ap.add_argument("--out", default=str(ROOT / "quant" / "config" / "holdings.local.csv"))
    a = ap.parse_args()
    if not re.fullmatch(r"\d{4}-\d{2}-\d{2}", a.as_of):
        raise SystemExit("--as-of must be YYYY-MM-DD")
    sql = ("select a.ticker, pos.market_value from assets a join positions pos on pos.asset_id = a.id "
           "where a.category = 'StockPort' and a.ticker is not null and coalesce(pos.note,'') not like 'backfill%' "
           f"and pos.as_of_date = (select max(p2.as_of_date) from positions p2 where p2.asset_id = a.id "
           f"and p2.as_of_date <= date '{a.as_of}' and coalesce(p2.note,'') not like 'backfill%') order by 1")
    rows = _db.query(sql, a.container)[1:]
    vals = {t: float(v) for t, v in rows if v}
    total = sum(vals.values())
    if total <= 0:
        raise SystemExit("no holdings found")
    Path(a.out).parent.mkdir(parents=True, exist_ok=True)
    with open(a.out, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["ticker", "weight_pct"])
        for t, v in vals.items():
            w.writerow([t, f"{100 * v / total:.6f}"])
    print(f"wrote {len(vals)} tickers (weights only) -> {a.out}")


if __name__ == "__main__":
    main()
