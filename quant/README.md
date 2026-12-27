# quant — data and config for the PortRisk project

- `data/prices.csv` — adj_close (THB), wide, filled non-trading days dropped; `MANIFEST.sha256` holds its hash.
  `prices_raw.csv` is the unfiltered export. Source: the app's `price_history` table (public market data).
- `config/holdings.local.csv` — real weights (%), git-ignored (disclosure not yet decided).
- Run order and commands: see `backend_py/README.md`. The training window is a parameter and is NOT locked yet.

## Research run (Theme A) — files and order

- `config/research.json` — pinned experiment config (split, universe rule, costs, lag, strategies, limit-derivation formula, baselines).
  Two hand-flipped flags are excluded from its pin: `thesis_confirmed_by_user`, `limits_approved_by_user`.
- `data/` — hash-pinned inputs: `prices.csv` (+`MANIFEST.sha256`), `benchmark.csv` TDEX.BK (+`BENCHMARK_MANIFEST.sha256`),
  `gold_th.csv` Thai gold bar buy-back (+`GOLD_MANIFEST.sha256`; built by `backend_py/scripts/fetch_gold_th.py`).
- `locks/limits.json` — universe, limits and best baseline derived from TRAIN by the pinned formula; `locks/trials.jsonl` — every run
  (feeds the Deflated Sharpe); `locks/test_run.json` — written by the one-shot test run (HEAD, hashes, status).
- `reports/` — generated tables/charts; `reports/SUMMARY.md|html` is the plain-language summary.

Order: `run_train.py` → read `reports/SUMMARY` → owner approves limits and commits → `run_test_once.py` (once).
Rehearsal without touching the test window: `run_test_once.py --fake`. Rebuild the summary: `build_summary.py`.
