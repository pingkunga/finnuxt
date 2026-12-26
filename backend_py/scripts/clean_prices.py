"""prices_raw.csv (long) -> prices.csv (wide, filled holidays dropped) + MANIFEST.sha256.
A date is dropped when EVERY symbol that has data on it shows a 0 return (a filled non-trading day).
Usage:  python backend_py/scripts/clean_prices.py [--raw PATH] [--out PATH]"""
from __future__ import annotations

import argparse
import hashlib
from pathlib import Path

import pandas as pd

ROOT = Path(__file__).resolve().parents[2]


def drop_filled_days(wide: pd.DataFrame) -> tuple[pd.DataFrame, list[pd.Timestamp]]:
    ret = wide.pct_change(fill_method=None)
    has_data = ret.notna().any(axis=1)
    all_zero = ((ret.fillna(0) == 0).all(axis=1)) & has_data
    dropped = list(wide.index[all_zero])
    return wide.loc[~all_zero], dropped


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--raw", default=str(ROOT / "quant" / "data" / "prices_raw.csv"))
    ap.add_argument("--out", default=str(ROOT / "quant" / "data" / "prices.csv"))
    a = ap.parse_args()
    raw = pd.read_csv(a.raw, parse_dates=["date"])
    wide = raw.pivot(index="date", columns="symbol", values="adj_close").sort_index()
    clean, dropped = drop_filled_days(wide)
    clean.to_csv(a.out, float_format="%.10g")
    digest = hashlib.sha256(Path(a.out).read_bytes()).hexdigest()
    (Path(a.out).parent / "MANIFEST.sha256").write_text(f"{digest}  {Path(a.out).name}\n", encoding="utf-8")
    print(f"{wide.shape[0]} dates -> {clean.shape[0]} kept; dropped {len(dropped)}: "
          f"{[d.strftime('%Y-%m-%d') for d in dropped]}")
    print(f"sha256 {digest}")


if __name__ == "__main__":
    main()
