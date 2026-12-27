"""Import the pinned public Thai gold-bar series (GOLD_TH_BAR) and the TDEX.BK benchmark into price_history.

Both series are public market data (no user column in price_history). The source files are the hash-pinned
CSVs in quant/data/, so the app (.NET) reads exactly the prices the Python research used.

SAFE BY DEFAULT: without --apply nothing is written anywhere.

  dry-run (no DB)         python backend_py/scripts/import_gold_to_db.py
  dry-run + compare       python backend_py/scripts/import_gold_to_db.py --container NAME
                          (read-only SELECTs: how many rows already exist / differ in that DB)
  write a SQL file        python backend_py/scripts/import_gold_to_db.py --out import_gold.sql
  apply (your own DB)     python backend_py/scripts/import_gold_to_db.py --apply --container NAME --confirm-db DBNAME

--apply needs an explicit container (no default) and --confirm-db that must equal current_database() of that
container, so a wrong container is refused. psql runs inside the container with the container's own
credentials (no password in this repo). One transaction; rerunning is idempotent.

Existing rows are kept (ON CONFLICT DO NOTHING) unless --overwrite is given. TDEX.BK rows synced earlier
from Yahoo therefore stay as they are; compare first with --container to see whether they differ.
close = adj_close for both symbols: the pinned files hold a single price column (gold bar buy-back price in
THB per baht-weight; TDEX adjusted close)."""
from __future__ import annotations

import argparse
import csv
import hashlib
import subprocess
import sys
from pathlib import Path

import _db

ROOT = Path(__file__).resolve().parents[2]
DATA = ROOT / "quant" / "data"
GOLD_SYMBOL = "GOLD_TH_BAR"
TDEX_SYMBOL = "TDEX.BK"
CURRENCY = "THB"


def _sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def _check_manifest(manifest: Path, data_file: Path) -> None:
    want = {}
    for line in manifest.read_text(encoding="utf-8").splitlines():
        parts = line.split()
        if len(parts) >= 2:
            want[parts[1].lstrip("*")] = parts[0]
    got = _sha256(data_file)
    if want.get(data_file.name) != got:
        sys.exit(f"{data_file.name}: sha256 does not match {manifest.name} - refusing to import")


def read_series() -> dict[str, list[tuple[str, str]]]:
    """symbol -> [(date, price as the exact text in the file)]. Text is kept to avoid float round-trips."""
    _check_manifest(DATA / "GOLD_MANIFEST.sha256", DATA / "gold_th.csv")
    _check_manifest(DATA / "BENCHMARK_MANIFEST.sha256", DATA / "benchmark.csv")
    out: dict[str, list[tuple[str, str]]] = {}
    with open(DATA / "gold_th.csv", newline="", encoding="utf-8") as f:
        r = csv.DictReader(f)
        out[GOLD_SYMBOL] = [(row["date"], row["close"]) for row in r if row["close"].strip()]
    with open(DATA / "benchmark.csv", newline="", encoding="utf-8") as f:
        r = csv.DictReader(f)
        out[TDEX_SYMBOL] = [(row["date"], row[TDEX_SYMBOL]) for row in r if row[TDEX_SYMBOL].strip()]
    for sym, rows in out.items():
        for d, p in rows:
            if not (len(d) == 10 and float(p) > 0):
                sys.exit(f"{sym}: bad row {d!r},{p!r}")
        if len({d for d, _ in rows}) != len(rows):
            sys.exit(f"{sym}: duplicate dates")
    return out


def build_sql(series: dict[str, list[tuple[str, str]]], overwrite: bool) -> str:
    action = ("DO UPDATE SET close = EXCLUDED.close, adj_close = EXCLUDED.adj_close, "
              "currency = EXCLUDED.currency, fetched_at = EXCLUDED.fetched_at") if overwrite else "DO NOTHING"
    lines = ["BEGIN;"]
    for sym, rows in series.items():
        vals = ",\n".join(f"  ('{sym}', DATE '{d}', {p}, {p}, '{CURRENCY}', now())" for d, p in rows)
        lines.append(f"INSERT INTO price_history (symbol, price_date, close, adj_close, currency, fetched_at) VALUES\n"
                     f"{vals}\nON CONFLICT (symbol, price_date) {action};")
    lines.append("COMMIT;")
    return "\n".join(lines) + "\n"


def compare(series: dict[str, list[tuple[str, str]]], container: str) -> None:
    """Read-only: how many of the file's rows already exist in that DB and how many differ."""
    for sym, rows in series.items():
        got = _db.query(f"select price_date, adj_close from price_history where symbol='{sym}' order by price_date",
                        container)[1:]
        have = {d: float(p) for d, p in got}
        same = diff = new = 0
        for d, p in rows:
            if d not in have:
                new += 1
            elif abs(have[d] - float(p)) <= 5e-7:
                same += 1
            else:
                diff += 1
        print(f"  {sym:<12} file {len(rows):>5} rows | in DB already: identical {same}, different {diff} | "
              f"would insert {new} (DB has {len(have)} rows for this symbol)")


def apply(sql: str, container: str, confirm_db: str) -> None:
    dbname = _db.query("select current_database()", container)[1][0]
    if dbname != confirm_db:
        sys.exit(f"--confirm-db {confirm_db!r} does not match the container's database {dbname!r}: refusing")
    cmd = ["docker", "exec", "-i", container, "sh", "-c",
           'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -X -q']
    subprocess.run(cmd, input=sql, check=True, text=True, encoding="utf-8")
    print(f"applied to database {dbname!r} in container {container!r}")


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--container", help="docker container running Postgres (read-only compare, or --apply)")
    ap.add_argument("--out", help="write the SQL to this file instead of (or as well as) applying")
    ap.add_argument("--apply", action="store_true", help="really write to the DB (needs --container, --confirm-db)")
    ap.add_argument("--confirm-db", help="database name that must match current_database() of the container")
    ap.add_argument("--overwrite", action="store_true", help="replace existing rows (default: keep them)")
    a = ap.parse_args()

    series = read_series()
    print("source files verified against their manifests")
    for sym, rows in series.items():
        print(f"  {sym:<12} {len(rows):>5} rows  {rows[0][0]} .. {rows[-1][0]}")
    sql = build_sql(series, a.overwrite)

    if a.container:
        print("compare with the DB (read-only):")
        compare(series, a.container)
    if a.out:
        Path(a.out).write_text(sql, encoding="utf-8")
        print(f"SQL written to {a.out} ({len(sql.splitlines())} lines)")
    if a.apply:
        if not (a.container and a.confirm_db):
            sys.exit("--apply needs --container and --confirm-db")
        apply(sql, a.container, a.confirm_db)
    else:
        print("dry-run: nothing written to any database")


if __name__ == "__main__":
    main()
