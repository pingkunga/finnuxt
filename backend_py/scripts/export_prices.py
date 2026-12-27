"""Export THB adj_close from price_history (market data, no user data) to quant/data/prices_raw.csv.
The two baseline series (GOLD_TH_BAR, TDEX.BK) are excluded: they live in their own pinned files, and mixing them into prices.csv
would change the pinned equity table.
Read-only. Usage:  python backend_py/scripts/export_prices.py [--container NAME] [--out PATH]"""
from __future__ import annotations

import argparse
import csv
from pathlib import Path

import _db

ROOT = Path(__file__).resolve().parents[2]


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--container", default=_db.DEFAULT_CONTAINER)
    ap.add_argument("--out", default=str(ROOT / "quant" / "data" / "prices_raw.csv"))
    a = ap.parse_args()
    rows = _db.query("select symbol, price_date, adj_close from price_history "
                     "where currency='THB' and adj_close is not null "
                     "and symbol not in ('GOLD_TH_BAR', 'TDEX.BK') order by symbol, price_date", a.container)   # baselines have their own pinned files
    header, body = rows[0], rows[1:]
    assert header == ["symbol", "price_date", "adj_close"], header
    Path(a.out).parent.mkdir(parents=True, exist_ok=True)
    with open(a.out, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["symbol", "date", "adj_close"])
        w.writerows(body)
    print(f"wrote {len(body)} rows, {len({r[0] for r in body})} symbols -> {a.out}")


if __name__ == "__main__":
    main()
