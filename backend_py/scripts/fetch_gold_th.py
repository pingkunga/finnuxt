"""Fetch Thai gold bar (96.5%) daily prices from the public monthly history pages.

Source: ทองคําราคา.com history pages, which republish the Gold Traders Association
announcements (goldtraders.or.th). One row per announcement; we keep the LAST
announcement of each calendar day, bar buy-back price ("รับซื้อ", THB per baht-weight).

Outputs (quant/data/):
  gold_th_daily.csv      date,bar_buy,bar_sell,announcements   (every calendar day listed)
  gold_th.csv            date,close   aligned to prices.csv trading dates (carry-forward), bar_buy
  GOLD_MANIFEST.sha256

Politeness: sequential, 3 s between requests, raw pages cached under quant/data/gold_raw/
(never re-downloaded). Stops on HTTP 403/429. Only public data is requested.

Look-ahead hygiene: prints only counts and the TRAIN-period summary. Test-period prices
are never printed.
"""
from __future__ import annotations

import argparse
import hashlib
import html
import re
import sys
import time
import urllib.parse
import urllib.request
from pathlib import Path

import pandas as pd

ROOT = Path(__file__).resolve().parents[2]
DATA = ROOT / "quant" / "data"
RAW = DATA / "gold_raw"
HOST = "xn--42cah7d0cxcvbbb9x.com"
MONTHS = ["มกราคม", "กุมภาพันธ์", "มีนาคม", "เมษายน", "พฤษภาคม", "มิถุนายน",
          "กรกฎาคม", "สิงหาคม", "กันยายน", "ตุลาคม", "พฤศจิกายน", "ธันวาคม"]
ROW = re.compile(
    r"(\d{2})/(\d{2})/(\d{4}) (\d{2}):(\d{2}) (\d+) ([\d,]+\.\d+) ([\d,]+\.\d+) ([\d,]+\.\d+) ([\d,]+\.\d+)"
)


class Blocked(RuntimeError):
    pass


def _get(path: str) -> str | None:
    url = "https://" + HOST + "/" + urllib.parse.quote(path)
    req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0 (academic research script; public data)"})
    try:
        with urllib.request.urlopen(req, timeout=40) as r:
            return r.read().decode("utf8", "replace")
    except urllib.error.HTTPError as e:
        if e.code in (403, 429):
            raise Blocked(f"HTTP {e.code} for {path}")
        return None
    except Exception:
        return None


def _text(h: str) -> str:
    t = re.sub(r"<script.*?</script>|<style.*?</style>", "", h, flags=re.S)
    return re.sub(r"\s+", " ", html.unescape(re.sub(r"<[^>]+>", " ", t)))


def month_page(year: int, month: int, pause: float) -> str | None:
    cache = RAW / f"{year}-{month:02d}.html"
    if cache.exists():
        return cache.read_text(encoding="utf8")
    be, name = year + 543, MONTHS[month - 1]
    slugs = [f"ราคาทองย้อนหลัง-เดือน-{name}-{be}", f"ราคาทองย้อนหลังเดือน-{name}-{be}",
             f"ราคาทองย้อนหลัง-เดือน-{name}-{be}/", f"ราคาทองย้อนหลังเดือน-{name}-{be}/"]
    if (year, month) == (pd.Timestamp.today().year, pd.Timestamp.today().month):
        slugs.append("ราคาทองย้อนหลัง/")  # the live page always shows the current month
    expect = f"/{month:02d}/{be}"
    for s in slugs:
        h = _get(s)
        time.sleep(pause)
        if h and expect in h and ROW.search(_text(h)):
            RAW.mkdir(parents=True, exist_ok=True)
            if slugs[-1] != "ราคาทองย้อนหลัง/" or s != slugs[-1]:
                cache.write_text(h, encoding="utf8")  # current month is not cached: it still changes
            return h
    return None


def parse(h: str) -> list[tuple]:
    rows = []
    for d, m, be, hh, mm, n, bb, bs, _o1, _o2 in ROW.findall(_text(h)):
        rows.append((f"{int(be) - 543:04d}-{m}-{d}", f"{hh}:{mm}", int(n),
                     float(bb.replace(",", "")), float(bs.replace(",", ""))))
    return rows


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--start", default="2021-10")
    ap.add_argument("--end", default="2026-12")
    ap.add_argument("--train-end", default="2024-10-31")
    ap.add_argument("--pause", type=float, default=3.0)
    ap.add_argument("--only", help="fetch one YYYY-MM and print its row count (smoke test)")
    a = ap.parse_args()

    if a.only:
        y, m = map(int, a.only.split("-"))
        h = month_page(y, m, a.pause)
        print("rows:", len(parse(h)) if h else None)
        return

    months = pd.period_range(a.start, a.end, freq="M")
    allrows, missing = [], []
    for p in months:
        h = month_page(p.year, p.month, a.pause)
        if h is None:
            missing.append(str(p))
            continue
        allrows += parse(h)
    if missing:
        print("MISSING months (no usable page):", ", ".join(missing))

    df = pd.DataFrame(allrows, columns=["date", "time", "n", "bar_buy", "bar_sell"])
    df = df.sort_values(["date", "time", "n"]).groupby("date", as_index=False).agg(
        bar_buy=("bar_buy", "last"), bar_sell=("bar_sell", "last"), announcements=("n", "max"))
    df.to_csv(DATA / "gold_th_daily.csv", index=False)

    trading = pd.read_csv(DATA / "prices.csv", usecols=[0], parse_dates=[0]).iloc[:, 0]
    s = df.set_index(pd.to_datetime(df["date"]))["bar_buy"]
    full = s.reindex(s.index.union(pd.DatetimeIndex(trading))).sort_index().ffill()
    aligned = full.reindex(pd.DatetimeIndex(trading))
    n_filled = int((~pd.DatetimeIndex(trading).isin(s.index)).sum())
    out = pd.DataFrame({"date": trading.dt.strftime("%Y-%m-%d"), "close": aligned.values})
    out.to_csv(DATA / "gold_th.csv", index=False)
    sha = hashlib.sha256((DATA / "gold_th.csv").read_bytes()).hexdigest()
    (DATA / "GOLD_MANIFEST.sha256").write_text(f"{sha}  gold_th.csv\n", encoding="utf8")

    tr = out[out["date"] <= a.train_end]
    print(f"days listed: {len(df)}  trading dates: {len(out)}  carried-forward: {n_filled}  "
          f"leading NaN: {int(out['close'].isna().sum())}")
    print(f"TRAIN only: {len(tr)} days, min {tr['close'].min():,.0f}, max {tr['close'].max():,.0f}")
    big = tr["close"].pct_change().abs()
    print(f"TRAIN max abs daily move: {big.max():.2%}")
    print("sha256", sha[:12])


if __name__ == "__main__":
    try:
        main()
    except Blocked as e:
        sys.exit(f"stopped: {e}")
