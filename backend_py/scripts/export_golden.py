"""Export TRAIN-only golden fixtures for the C# parity tests (backend/.../WalkForwardParityTests.cs).

Everything here is truncated at split.train_end BEFORE any computation; the test window is never read. The fixtures are
ENGINE fixtures, not research trials: nothing is written to quant/locks/trials.jsonl. Several cases use deliberately extreme
parameters (low kill drawdown, low calendar-year cap, lag 0/2, live_from, a late-listed name) so every branch of the engine is
exercised, which the main train run alone does not do (its kill rule never fired and all 15 names have full history).

Output (quant/golden/):
  stats.json         summary / calendar years / cap breaches / tracking error / risk contribution per case
  held.csv           drifted weights at each live close for two cases (kill path, late-listed name)
  prices_train.csv   equity columns (incl. SCB.BK, which lists late) + TDEX.BK + GOLD_TH aligned to the equity dates, train only
  cases.json         engine parameters, universe, events and the first/last dates of each case
  nav.csv            case,date,nav,turnover,cost,in_cash          (one row per live day)
  weights.csv        case,date,symbol,weight                      (target weights at each execution date)
Floats are written with Python's shortest round-trip repr (17 significant digits when needed).

Usage: python backend_py/scripts/export_golden.py
"""
from __future__ import annotations

import csv
import json
import sys
from pathlib import Path

import pandas as pd

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "backend_py"))
from quant_py.baselines import load_baseline_prices, run_fixed_mix  # noqa: E402
from quant_py.loader import read_prices  # noqa: E402
from quant_py.research import risk_contribution_table, verify_manifests  # noqa: E402
from quant_py.stats import calendar_year_returns, count_cap_breaches, summarize, tracking_error  # noqa: E402
from quant_py.walkforward import KillRule, run_walkforward  # noqa: E402

OUT = ROOT / "quant" / "golden"


def main() -> None:
    cfg = json.loads((ROOT / "quant/config/research.json").read_text(encoding="utf-8"))
    limits = json.loads((ROOT / "quant/locks/limits.json").read_text(encoding="utf-8"))
    verify_manifests(ROOT)
    sp, wf, uni = cfg["split"], cfg["walkforward"], cfg["universe"]
    train_end = sp["train_end"]
    universe = limits["universe"]                      # the 15 names of the locked train universe
    full = read_prices(str(ROOT / uni["prices_file"])).loc[: pd.Timestamp(train_end)]   # truncate FIRST
    assert full.index.max() <= pd.Timestamp(train_end)
    eq16 = list(universe) + ["SCB.BK"]
    px16 = full[sorted(eq16)]                          # sorted like prices.csv columns
    px15 = full[universe]
    bpx = load_baseline_prices(cfg, ROOT, full.index)  # TDEX.BK, GOLD_TH, CASH (CASH is synthetic: rebuilt in C#)
    assert bpx.index.max() <= pd.Timestamp(train_end)

    OUT.mkdir(parents=True, exist_ok=True)
    inputs = pd.concat([px16, bpx[["TDEX.BK", "GOLD_TH"]]], axis=1)
    inputs.index.name = "date"
    inputs.to_csv(OUT / "prices_train.csv")

    common = dict(lookback=wf["lookback_days"], max_weight=uni["max_weight"], min_names=uni["min_names"],
                  bps_per_side=cfg["costs"]["bps_per_side"], cash_annual=cfg["risk_free_annual"],
                  annualization=cfg["annualization_days"], end=train_end)
    sparams = {n: {k: v for k, v in p.items() if k != "base"} for n, p in cfg["strategies"].items()}
    cap = cfg["risk_limits"]["calendar_year_loss_cap"]
    cool = cfg["risk_limits"]["kill_rule"]["cooldown_trading_days"]

    # name -> (strategy, universe_key, lag, kill dict | None, live_from)
    cases: dict[str, dict] = {}
    for s in ("equal", "inverse_vol", "erc", "min_variance", "momentum_tilt"):
        cases[s] = dict(strategy=s, universe="15", lag=1, kill=None, live_from=None)
    cases["equal_lag0"] = dict(strategy="equal", universe="15", lag=0, kill=None, live_from=None)
    cases["equal_lag2"] = dict(strategy="equal", universe="15", lag=2, kill=None, live_from=None)
    cases["equal_kill_dd"] = dict(strategy="equal", universe="15", lag=1, live_from=None,
                                  kill=dict(max_drawdown=0.12, cooldown_days=cool, calendar_year_cap=None))
    cases["equal_kill_cap"] = dict(strategy="equal", universe="15", lag=1, live_from=None,
                                   kill=dict(max_drawdown=None, cooldown_days=cool, calendar_year_cap=0.10))
    cases["inverse_vol_overlay_locked"] = dict(strategy="inverse_vol", universe="15", lag=1, live_from=None,
                                               kill=dict(max_drawdown=limits["kill_drawdown"], cooldown_days=cool, calendar_year_cap=cap))
    cases["erc_live_from"] = dict(strategy="erc", universe="15", lag=1, kill=None, live_from="2023-10-31")
    cases["erc_scb_late"] = dict(strategy="erc", universe="16", lag=1, kill=None, live_from=None)

    meta, nav_rows, w_rows = {}, [], []
    results: dict = {}
    for name, c in cases.items():
        px = px15 if c["universe"] == "15" else px16
        kill = KillRule(**c["kill"]) if c["kill"] else None
        res = run_walkforward(px, c["strategy"], lag=c["lag"], kill=kill, strategy_params=sparams[c["strategy"]],
                              live_from=c["live_from"], **{k: v for k, v in common.items()})
        results[name] = res
        meta[name] = dict(kind="strategy", **c, columns=list(px.columns), events=res.events,
                          first=str(res.nav.index[0].date()), last=str(res.nav.index[-1].date()),
                          n_days=int(len(res.nav)), n_trades=int(len(res.weights)))
        for d in res.nav.index:
            nav_rows.append((name, d.date().isoformat(), repr(float(res.nav[d])), repr(float(res.turnover[d])),
                             repr(float(res.cost[d])), int(bool(res.in_cash[d]))))
        for d, row in res.weights.iterrows():
            for sym, w in row.items():
                w_rows.append((name, d.date().isoformat(), sym, repr(float(w))))

    start = pd.Timestamp(meta["equal"]["first"])
    for bname in ("tdex_gold_60_40", "tdex_cash_60_40", "tdex_hold"):
        mix = cfg["baselines"]["list"][bname]
        res = run_fixed_mix(bpx, mix, start=start, bps_per_side=cfg["costs"]["bps_per_side"], end=train_end)
        results[bname] = res
        meta[bname] = dict(kind="fixed_mix", mix=mix, start=str(start.date()), bps_per_side=cfg["costs"]["bps_per_side"],
                           first=str(res.nav.index[0].date()), last=str(res.nav.index[-1].date()),
                           n_days=int(len(res.nav)), n_trades=int((res.turnover > 0).sum()), events=[])
        for d in res.nav.index:
            nav_rows.append((bname, d.date().isoformat(), repr(float(res.nav[d])), repr(float(res.turnover[d])),
                             repr(float(res.cost[d])), 0))

    with open(OUT / "nav.csv", "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f); w.writerow(["case", "date", "nav", "turnover", "cost", "in_cash"]); w.writerows(nav_rows)
    with open(OUT / "weights.csv", "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f); w.writerow(["case", "date", "symbol", "weight"]); w.writerows(w_rows)
    engine = dict(common, end=train_end, cooldown_note="cooldown_days from research.json risk_limits.kill_rule",
                  strategy_params=sparams)
    (OUT / "cases.json").write_text(json.dumps({"engine": engine, "cases": meta}, indent=1, ensure_ascii=False), encoding="utf-8")

    # ---- stats fixtures (NEW files; the four files above must stay byte-identical) --------------------------------------
    rf, ann = cfg["risk_free_annual"], cfg["annualization_days"]
    alpha, loss_cap = cfg["risk_limits"]["var_es_alpha"], cfg["risk_limits"]["calendar_year_loss_cap"]
    best = limits["best_baseline"]
    stats: dict = {"rf_annual": rf, "alpha": alpha, "loss_cap": loss_cap, "best_baseline": best, "summary": {}, "calendar": {},
                   "breach": {}, "tracking_error": {}, "risk_contribution": {}}
    for name, res in results.items():
        st = summarize(res.daily_return, res.turnover, rf, alpha)
        stats["summary"][name] = {k: float(v) for k, v in st.items()}
        cal = calendar_year_returns(res.daily_return)
        stats["calendar"][name] = [{"year": int(y), "return": float(r["return"]), "days": int(r["days"])} for y, r in cal.iterrows()]
        stats["breach"][name] = count_cap_breaches(res.daily_return, loss_cap)
        stats["tracking_error"][name] = float(tracking_error(res.daily_return, results[best].daily_return))
    for name in ("erc", "equal_kill_dd", "erc_scb_late"):
        px = px15 if cases[name]["universe"] == "15" else px16
        tbl = risk_contribution_table({"raw": {name: results[name]}, "prices": px}, name)
        stats["risk_contribution"][name] = [
            {"symbol": sym, "weight": float(r["weight"]), "risk_contribution": float(r["risk_contribution"]),
             "date": r["date"], "when": r["when"]} for sym, r in tbl.iterrows()]
    (OUT / "stats.json").write_text(json.dumps(stats, indent=1, ensure_ascii=False), encoding="utf-8")
    with open(OUT / "held.csv", "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f); w.writerow(["case", "date", "symbol", "held"])
        for name in ("equal_kill_dd", "erc_scb_late"):          # a kill path and a late-listed name: held weights drift and go to 0
            for d, row in results[name].held.iterrows():
                for sym, v in row.items():
                    w.writerow([name, d.date().isoformat(), sym, repr(float(v))])

    print(f"wrote {OUT} (train only, last date {inputs.index.max().date()})")
    for n, m in meta.items():
        ev = m["events"]
        print(f"  {n:<28} days {m['n_days']:>4} trades {m['n_trades']:>3} first {m['first']} events {len(ev)}"
              + (f"  e.g. {ev[0]} | {ev[-1]}" if ev else ""))


if __name__ == "__main__":
    main()
