"""ONE-SHOT test run (and its rehearsal on a fake split inside train).

    python backend_py/scripts/run_test_once.py --fake     # rehearsal: fake test = the last 12 months of TRAIN, no lock, outputs FAKE
    python backend_py/scripts/run_test_once.py            # the real run: refuses unless every safeguard below holds

Safeguards of the real run (each failure stops BEFORE any test-window number is computed):
  1. data files match their manifests and the hashes recorded in quant/locks/limits.json
  2. research.json (ignoring the two approval flags) matches the config_pin in limits.json
  3. limits_approved_by_user is true in research.json (the owner flips it after reading the limits)
  4. git working tree is clean for code, config, data and limits.json (the owner commits first); HEAD is recorded
  5. quant/locks/test_run.json does not exist (no rerun); --allow-rerun is recorded as a rerun in the lock
  6. every universe asset has complete data over train_start..test_end (only counts and dates are printed, never prices)
A "started" lock is written before computing, so a crash cannot be retried for free.
"""
from __future__ import annotations

import argparse
import datetime as dt
import json
import subprocess
import sys
from pathlib import Path

import numpy as np
import pandas as pd

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "backend_py"))
from quant_py.loader import coverage_report, read_prices  # noqa: E402
from quant_py.research import (calendar_table, charts, config_pin, cost_tables, dsr_table, metrics_table, read_trial_srs,  # noqa: E402
                               risk_contribution_table, run_stage, sha256, shift_table, tracking_table, verify_manifests)

LOCKS = ROOT / "quant" / "locks"
WATCHED = ["backend_py", "quant/config", "quant/data", "quant/locks/limits.json", ".gitignore"]


def git(*args: str) -> str:
    return subprocess.run(["git", *args], cwd=ROOT, capture_output=True, text=True, check=True).stdout.strip()


def limit_check(stage: dict, limits: dict) -> pd.DataFrame:
    rows = []
    for n, r in stage["raw"].items():
        x = r.daily_return.dropna()
        dd = float((r.nav / r.nav.cummax() - 1.0).min())
        worst = np.sort(x.to_numpy())[: max(1, int(np.ceil(round(len(x) * 0.05, 9))))]
        rows.append({"name": n, "max_drawdown": dd, "mdd_limit": -limits["mdd_limit"], "mdd_breached": dd < -limits["mdd_limit"],
                     "share_days_below_var_limit": float((x < -limits["var95_daily_limit"]).mean()),
                     "es95_daily": float(-worst.mean()), "es_limit": limits["es95_daily_limit"],
                     "es_breached": bool(-worst.mean() > limits["es95_daily_limit"]),
                     "overlay_exit_events": len(stage["overlay"][n].events)})
    return pd.DataFrame(rows).set_index("name")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--fake", action="store_true")
    ap.add_argument("--allow-rerun", action="store_true")
    a = ap.parse_args()
    cfg_path = ROOT / "quant/config/research.json"
    cfg = json.loads(cfg_path.read_text(encoding="utf-8"))
    sp, wf, uni = cfg["split"], cfg["walkforward"], cfg["universe"]
    limits = json.loads((LOCKS / "limits.json").read_text(encoding="utf-8"))
    bps, lag, shift_lag = cfg["costs"]["bps_per_side"], wf["execution_lag_days"], wf["shift_test_lag_days"]
    label = "FAKE-SPLIT" if a.fake else "TEST"

    shas = verify_manifests(ROOT)                                                                  # 1
    if shas != limits["data_sha256"]:
        raise SystemExit("data files differ from the hashes recorded in limits.json")
    if config_pin(cfg) != limits["config_pin"]:                                                    # 2
        raise SystemExit("research.json changed after the limits were derived")

    if a.fake:
        window_end = "2024-10-31"                         # inside TRAIN: no test-window row is ever loaded
        live_from, first_day = "2023-10-31", "2023-11-01"
        out = ROOT / "quant" / "reports" / "fake_split"
    else:
        window_end, live_from, first_day = sp["test_end"], sp["train_end"], sp["test_start"]
        out = ROOT / "quant" / "reports" / "test"
        if not cfg.get("limits_approved_by_user"):                                                 # 3
            raise SystemExit("limits_approved_by_user is false in research.json: the owner must approve the limits first")
        dirty = git("status", "--porcelain", "--", *WATCHED)                                       # 4
        if dirty:
            raise SystemExit("uncommitted changes in code/config/data/limits (commit first):\n" + dirty)
        lock_path = LOCKS / "test_run.json"
        if lock_path.exists() and not a.allow_rerun:                                               # 5
            raise SystemExit("test_run.json exists: the test window was already run once. (--allow-rerun is recorded)")
        full = read_prices(str(ROOT / uni["prices_file"]))[limits["universe"]]                     # 6
        cov = coverage_report(full, sp["train_start"], sp["test_end"])
        bad = cov[~cov["covered"]]
        if len(bad):
            raise SystemExit("universe assets without complete data over train_start..test_end:\n"
                             + bad[["first", "last", "coverage", "reason"]].to_string())
        print(f"data completeness over {sp['train_start']}..{sp['test_end']}: all {len(limits['universe'])} assets covered")
        prev = json.loads(lock_path.read_text(encoding="utf-8")) if lock_path.exists() else None
        lock = {"status": "started", "started_at": dt.datetime.now().isoformat(timespec="seconds"),
                "head": git("rev-parse", "HEAD"), "config_pin": limits["config_pin"], "data_sha256": shas,
                "rerun_of": prev, "window": f"{first_day}..{window_end}"}
        LOCKS.mkdir(parents=True, exist_ok=True)
        lock_path.write_text(json.dumps(lock, indent=1, ensure_ascii=False), encoding="utf-8")

    stage = run_stage(cfg, ROOT, limits["universe"], end=window_end, live_from=live_from, bps=bps, lag=lag,
                      kill_mdd=limits["kill_drawdown"], shift_lag=shift_lag)
    out.mkdir(parents=True, exist_ok=True)
    pd.set_option("display.width", 220); pd.set_option("display.max_columns", 30)
    mt = metrics_table(stage, cfg)
    print(f"\n[{label}] first execution {stage['start'].date()} to {window_end}, {bps} bps/side, lag {lag}")
    print(mt.drop(columns="kind").round(4).to_string())
    tables = {
        "metrics": mt, "calendar_years": calendar_table(stage), "risk_contribution": risk_contribution_table(stage, cfg["primary_config"]),
        "tracking_error": tracking_table(stage, limits["best_baseline"]), "costs": cost_tables(stage, cfg, bps, limits["best_baseline"]),
        "shift_test": shift_table(stage, cfg), "limit_check": limit_check(stage, limits),
        "dsr": dsr_table(stage, cfg, read_trial_srs(LOCKS / "trials.jsonl", cfg["annualization_days"]))}
    for k, df in tables.items():
        print(f"\n{k}:"); print(df.round(4).to_string())
        df.to_csv(out / f"{k}.csv")
    stage["raw"][cfg["primary_config"]].weights.to_csv(out / "target_weights.csv")
    charts(stage, out, label, cfg["primary_config"])
    digest = sha256(out / "metrics.csv")
    if not a.fake:
        lock = json.loads((LOCKS / "test_run.json").read_text(encoding="utf-8"))
        lock.update(status="completed", finished_at=dt.datetime.now().isoformat(timespec="seconds"), metrics_sha256=digest)
        (LOCKS / "test_run.json").write_text(json.dumps(lock, indent=1, ensure_ascii=False), encoding="utf-8")
    print(f"\n[{label}] outputs in {out} (metrics sha256 {digest[:12]})")


if __name__ == "__main__":
    main()
