"""TRAIN-only research run: universe, all strategies (raw and with the risk overlay), baselines, derived limits and extras.

Reads quant/config/research.json. Prices are truncated at train_end before anything else; the engine also refuses later dates.
The test window is never read here.

First run derives quant/locks/limits.json by the formula pinned in research.json (limit = multiple x the primary strategy's raw
TRAIN MDD / VaR / ES; best baseline = highest TRAIN Sharpe). Re-deriving needs --rederive and is recorded in the file.

Usage: python backend_py/scripts/run_train.py [--tag NAME] [--no-log] [--rederive]
"""
from __future__ import annotations

import argparse
import datetime as dt
import json
import sys
from pathlib import Path

import pandas as pd

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "backend_py"))
from quant_py.loader import build_universe, read_prices  # noqa: E402
from quant_py.research import (BASELINE_ORDER, calendar_table, charts, cost_tables, dsr_table, metrics_table, read_trial_srs,  # noqa: E402
                               risk_contribution_table, run_stage, config_pin, shift_table, tracking_table, verify_manifests)
from quant_py.stats import summarize  # noqa: E402

LOCKS = ROOT / "quant" / "locks"


def log_trials(tag: str, label: str, bps: float, lag: int, kill_dd, variant_map: dict) -> None:
    with (LOCKS / "trials.jsonl").open("a", encoding="utf-8") as f:
        for variant, runs in variant_map.items():
            for name, res in runs.items():
                st = summarize(res.daily_return, res.turnover, 0.02, 0.95)
                f.write(json.dumps({"at": dt.datetime.now().isoformat(timespec="seconds"), "window": label, "tag": tag,
                                    "variant": variant, "strategy": name, "bps": bps,
                                    "kill_dd": kill_dd if variant == "overlay" else None, "lag": lag, "sharpe": st["sharpe"],
                                    "cagr": st["cagr"], "max_drawdown": st["max_drawdown"], "days": st["days"]}) + "\n")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--config", default=str(ROOT / "quant/config/research.json"))
    ap.add_argument("--tag", default="train-main")
    ap.add_argument("--no-log", action="store_true")
    ap.add_argument("--rederive", action="store_true")
    a = ap.parse_args()
    cfg = json.loads(Path(a.config).read_text(encoding="utf-8"))
    sp, wf, uni, rl = cfg["split"], cfg["walkforward"], cfg["universe"], cfg["risk_limits"]
    shas = verify_manifests(ROOT)
    bps, lag, shift_lag = cfg["costs"]["bps_per_side"], wf["execution_lag_days"], wf["shift_test_lag_days"]
    train_end = sp["train_end"]

    full = read_prices(str(ROOT / uni["prices_file"])).loc[: pd.Timestamp(train_end)]       # truncate FIRST
    assert full.index.max() <= pd.Timestamp(train_end)
    keep, report = build_universe(full, sp["train_start"], train_end, incomplete_history=uni["incomplete_history"],
                                  force_include=uni["force_include"], force_exclude=uni["force_exclude"])
    print("Universe decisions (train window):")
    print(report[["first", "coverage", "decision"]].round(3).to_string())

    limits_path = LOCKS / "limits.json"
    LOCKS.mkdir(parents=True, exist_ok=True)
    d = rl["kill_rule"]["limit_derivation"]
    if limits_path.exists() and not a.rederive:
        limits = json.loads(limits_path.read_text(encoding="utf-8"))
        print(f"\nusing existing limits {limits_path.name} (derived {limits['derived_at']})")
    else:
        s0 = run_stage(cfg, ROOT, keep, end=train_end, live_from=None, bps=bps, lag=lag, kill_mdd=None)
        m0 = metrics_table(s0, cfg)
        prim = m0.loc[cfg["primary_config"]]
        mult_m, mult_v = d["mdd_limit_multiple_of_primary_train_mdd"], d["var_es_limit_multiple_of_primary_train"]
        base = m0.loc[BASELINE_ORDER, "sharpe"]
        limits = {"derived_at": dt.datetime.now().isoformat(timespec="seconds"), "window": f"{sp['train_start']}..{train_end}",
                  "universe": keep, "primary": cfg["primary_config"],
                  "mdd_limit": round(mult_m * abs(prim["max_drawdown"]), 6),
                  "var95_daily_limit": round(mult_v * prim["var95_daily"], 6),
                  "es95_daily_limit": round(mult_v * prim["es95_daily"], 6),
                  "kill_drawdown": round(mult_m * abs(prim["max_drawdown"]), 6),
                  "calendar_year_loss_cap": rl["calendar_year_loss_cap"], "best_baseline": str(base.idxmax()),
                  "best_baseline_train_sharpe": round(float(base.max()), 4),
                  "config_pin": config_pin(cfg), "data_sha256": shas,
                  "rederived": bool(a.rederive and limits_path.exists())}
        limits_path.write_text(json.dumps(limits, indent=1, ensure_ascii=False), encoding="utf-8")
        print(f"\nderived limits -> {limits_path}")
    if limits["universe"] != keep:
        raise SystemExit("universe differs from the one in limits.json: re-derive explicitly with --rederive")
    print(json.dumps({k: v for k, v in limits.items() if k not in ("universe", "data_sha256")}, indent=1))

    kill_dd = limits["kill_drawdown"]
    stage = run_stage(cfg, ROOT, keep, end=train_end, live_from=None, bps=bps, lag=lag, kill_mdd=kill_dd, shift_lag=shift_lag)
    out = ROOT / "quant" / "reports" / "train"
    out.mkdir(parents=True, exist_ok=True)
    pd.set_option("display.width", 220); pd.set_option("display.max_columns", 30)
    mt = metrics_table(stage, cfg)
    print(f"\nTRAIN only, live from {stage['start'].date()} to {train_end}, cost {bps} bps/side, execution lag {lag}, "
          f"kill drawdown {kill_dd:.4f}")
    print(mt.drop(columns="kind").round(4).to_string())
    cal = calendar_table(stage)
    print("\nCalendar-year returns (partial years have fewer days):"); print(cal.round(4).to_string())
    rc = risk_contribution_table(stage, cfg["primary_config"])
    print(f"\nRisk contribution vs weight ({cfg['primary_config']}, raw):"); print(rc.round(4).to_string())
    tr = tracking_table(stage, limits["best_baseline"]); print("\nTracking error:"); print(tr.round(4).to_string())
    ct = cost_tables(stage, cfg, bps, limits["best_baseline"])
    print("\nCost scenarios and break-even (bps per side):"); print(ct.round(4).to_string())
    sh = shift_table(stage, cfg); print(f"\nShift test (decision applied {shift_lag - lag} more day later):"); print(sh.round(4).to_string())
    if not a.no_log:
        log_trials(a.tag, "train", bps, lag, kill_dd, {"raw": stage["raw"], "overlay": stage["overlay"]})
        for mult in d["sensitivity_multiples"]:
            kd = round(kill_dd / d["mdd_limit_multiple_of_primary_train_mdd"] * mult, 6)
            s2 = run_stage(cfg, ROOT, keep, end=train_end, live_from=None, bps=bps, lag=lag, kill_mdd=kd)
            log_trials(f"{a.tag}-sens{mult}", "train", bps, lag, kd, {"overlay": s2["overlay"]})
            m2 = metrics_table(s2, cfg)
            print(f"sensitivity kill drawdown {kd:.4f} (x{mult}): MDD equal {m2.loc['equal+overlay', 'max_drawdown']:.3f}, "
                  f"erc {m2.loc['erc+overlay', 'max_drawdown']:.3f}")
    dsr = dsr_table(stage, cfg, read_trial_srs(LOCKS / "trials.jsonl", cfg["annualization_days"]))
    print("\nDeflated Sharpe (all trials logged so far, train):"); print(dsr.round(4).to_string())
    for name, df in {"metrics": mt, "calendar_years": cal, "risk_contribution": rc, "tracking_error": tr, "costs": ct,
                     "shift_test": sh, "dsr": dsr}.items():
        df.to_csv(out / f"{name}.csv")
    charts(stage, out, "TRAIN", cfg["primary_config"])
    print(f"\nwrote tables and charts to {out}")


if __name__ == "__main__":
    main()
