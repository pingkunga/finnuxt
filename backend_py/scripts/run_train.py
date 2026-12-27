"""Run all strategies on the TRAIN window only and log every run to quant/locks/trials.jsonl (Deflated Sharpe needs the count).

Reads quant/config/research.json. Prices are truncated at train_end immediately after loading; the walk-forward engine also
refuses anything past it. Nothing here touches the test window.

Usage: python backend_py/scripts/run_train.py [--bps 20] [--tag baseline] [--kill-dd 0.30]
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
from quant_py.baselines import load_baseline_prices, run_fixed_mix  # noqa: E402
from quant_py.loader import build_universe, read_prices  # noqa: E402
from quant_py.stats import summarize  # noqa: E402
from quant_py.walkforward import KillRule, run_walkforward  # noqa: E402


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--config", default=str(ROOT / "quant/config/research.json"))
    ap.add_argument("--bps", type=float, default=None)
    ap.add_argument("--kill-dd", type=float, default=None, help="drawdown kill rule threshold (train-tuned), e.g. 0.30")
    ap.add_argument("--tag", default="baseline")
    ap.add_argument("--no-log", action="store_true")
    a = ap.parse_args()
    cfg = json.loads(Path(a.config).read_text(encoding="utf-8"))
    sp, wf, uni = cfg["split"], cfg["walkforward"], cfg["universe"]
    prices = read_prices(str(ROOT / uni["prices_file"])).loc[: pd.Timestamp(sp["train_end"])]   # truncate FIRST
    assert prices.index.max() <= pd.Timestamp(sp["train_end"])
    keep, report = build_universe(prices, sp["train_start"], sp["train_end"], incomplete_history=uni["incomplete_history"],
                                  force_include=uni["force_include"], force_exclude=uni["force_exclude"])
    prices = prices[keep]
    print("Universe decisions:")
    print(report[["first", "coverage", "decision"]].round(3).to_string())
    bps = a.bps if a.bps is not None else cfg["costs"]["bps_per_side"]
    kill = KillRule(max_drawdown=a.kill_dd, cooldown_days=cfg["risk_limits"]["kill_rule"]["cooldown_trading_days"],
                    calendar_year_cap=cfg["risk_limits"]["calendar_year_loss_cap"]) if a.kill_dd is not None else None
    log = ROOT / "quant/locks/trials.jsonl"
    log.parent.mkdir(parents=True, exist_ok=True)
    rows = []
    for name, params in cfg["strategies"].items():
        sp_params = {k: v for k, v in params.items() if k != "base"}
        res = run_walkforward(prices, name, lookback=wf["lookback_days"], max_weight=uni["max_weight"], min_names=uni["min_names"],
                              bps_per_side=bps, kill=kill, strategy_params=sp_params, end=sp["train_end"])
        st = summarize(res.daily_return, res.turnover, cfg["risk_free_annual"], cfg["risk_limits"]["var_es_alpha"])
        st.update(strategy=name, live_from=str(res.nav.index[0].date()), names_last=int((res.weights.iloc[-1] > 0).sum()))
        rows.append(st)
        if not a.no_log:
            with log.open("a", encoding="utf-8") as f:
                f.write(json.dumps({"at": dt.datetime.now().isoformat(timespec="seconds"), "window": "train", "tag": a.tag,
                                    "strategy": name, "bps": bps, "kill_dd": a.kill_dd, "sharpe": st["sharpe"],
                                    "cagr": st["cagr"], "max_drawdown": st["max_drawdown"], "days": st["days"]}) + "\n")
    # baselines: same first live date as the strategies, same cost, same month-end rebalance (not logged: nothing is tuned)
    start = pd.Timestamp(rows[0]["live_from"])
    bpx = load_baseline_prices(cfg, ROOT, prices.index)
    for name, mix in cfg["baselines"]["list"].items():
        if not isinstance(mix, dict):
            continue
        res = run_fixed_mix(bpx, mix, start=start, bps_per_side=bps, end=sp["train_end"])
        st = summarize(res.daily_return, res.turnover, cfg["risk_free_annual"], cfg["risk_limits"]["var_es_alpha"])
        st.update(strategy="BASE:" + name, live_from=str(start.date()), names_last=len(mix))
        rows.append(st)
    df = pd.DataFrame(rows).set_index("strategy")
    pd.set_option("display.width", 200)
    print(f"TRAIN only, live from {rows[0]['live_from']} to {prices.index.max().date()}, cost {bps} bps/side, kill_dd={a.kill_dd}")
    print(df[["days", "cagr", "ann_vol", "sharpe", "max_drawdown", "es95_daily", "worst_calendar_year", "turnover_per_year", "names_last"]]
          .round(4).to_string())


if __name__ == "__main__":
    main()
