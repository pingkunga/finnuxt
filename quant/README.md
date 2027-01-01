# quant — portfolio risk research: data, locks, reports and how to reproduce them

Research behind the app's **Risk** (`/risk`) and **Research** (`/research`) pages: how risk-based weighting
(inverse-vol, ERC, min-variance) compares with equal weight on a Thai stock portfolio, judged on MDD, ES95 and Sharpe, net of
trading costs, against investable baselines. The reference implementation is Python (`backend_py/quant_py/`); the app's C# port
(`backend/src/.../Common/Finance/`) is proven equal to it by parity tests.

Everything here is **exploratory research, not investment advice.** The test-window result is weak (see
`reports/SUMMARY_TEST.md`: Deflated Sharpe < 0.5 for every method).

## What is in this folder

| Path | Content |
|---|---|
| `config/research.json` | The pinned experiment: split dates, universe rule, costs, lag, strategies, limit-derivation formula, baselines. Two hand-flipped flags (`thesis_confirmed_by_user`, `limits_approved_by_user`) are excluded from its pin |
| `data/prices.csv` | Adjusted close (THB), wide, filled non-trading days dropped. Hash in `MANIFEST.sha256`. Source: the app's `price_history` (public market data, no user data) |
| `data/benchmark.csv` | TDEX.BK (ThaiDEX SET50 ETF), dividends included. Hash in `BENCHMARK_MANIFEST.sha256` |
| `data/gold_th.csv` | Thai gold bar 96.5% buy-back price. Hash in `GOLD_MANIFEST.sha256`. Source: public monthly history pages that republish the Gold Traders Association announcements |
| `config/holdings.local.csv` | Real weights. Private, git-ignored, **not needed to reproduce anything** |
| `locks/limits.json` | Universe, limits and best baseline, derived from TRAIN only by the pinned formula (limit = 1.25 × the primary strategy's raw train MDD / VaR / ES) |
| `locks/trials.jsonl` | Every run that was made (feeds the Deflated Sharpe trial count) |
| `locks/test_run.json` | Written by the one-shot test run: git HEAD, data and config hashes, status, `metrics_sha256` |
| `golden/` | TRAIN-only fixtures exported from Python for the C# parity tests |
| `reports/train`, `reports/test` | Generated tables and charts (CSV and PNG) |
| `reports/SUMMARY_TRAIN.*`, `reports/SUMMARY_TEST.*` | Plain-language summaries in Thai (Markdown and HTML), built from the CSVs |

Conventions shared by Python and C#: simple daily returns, 252-day annualisation, sample std (ddof = 1); historical VaR/ES by order
statistic; long-only weights with a 20% cap; monthly rebalance at month-end; decide at close t, trade at close t+1; cost charged on
turnover Σ|new weight − pre-rebalance weight|; cash earns 2% a year.

## Reproduce

### 0. Prerequisites
Python 3.12 and `pip install -r backend_py/requirements.txt` (numpy, scipy, pandas). For the C# parity tests: .NET 10 SDK.
Run every command from the repository root.

### 1. Check the pinned data (no database needed)
The three CSVs in `data/` are committed, so the database and the download scripts can be skipped. Check their hashes
(the manifests have Windows line endings, hence the `tr`):

```bash
cd quant/data
for m in MANIFEST BENCHMARK_MANIFEST GOLD_MANIFEST; do tr -d '\r' < $m.sha256 | sha256sum -c -; done
cd ../..
```
Expected: `prices.csv: OK`, `benchmark.csv: OK`, `gold_th.csv: OK`.

### 2. Tests
```bash
python -m unittest discover -s backend_py/tests -v
dotnet test backend/PortfolioTracker.slnx        # includes the Python-vs-C# parity tests
```

### 3. TRAIN run (reads data only up to `split.train_end`; the test window is never read)
```bash
python backend_py/scripts/run_train.py           # --tag NAME, --no-log, --rederive (recorded)
python backend_py/scripts/build_summary.py       # train summary (and test summary when reports/test exists)
```
The first run derives `locks/limits.json` by the pinned formula. Tables and charts go to `reports/train/`.

### 4. Approve and lock (done by the owner, by hand)
Read the limits, set `limits_approved_by_user` to true in `config/research.json`, and **commit**. The real test run refuses to start
on a dirty working tree.

### 5. Rehearsal, then the one-shot TEST run
```bash
python backend_py/scripts/run_test_once.py --fake   # fake test = the last 12 months of TRAIN; writes reports/fake_split/, no lock
python backend_py/scripts/run_test_once.py          # the real run, once
```
The real run refuses unless all of these hold (each check happens before any test-window number is computed):
1. data files match their manifests and the hashes recorded in `locks/limits.json`;
2. `research.json` (ignoring the two approval flags) matches the `config_pin` in `limits.json`;
3. `limits_approved_by_user` is true;
4. the git working tree is clean for code, config, data and `limits.json`, and HEAD is recorded;
5. `locks/test_run.json` does not exist (`--allow-rerun` overrides, and is recorded as a rerun);
6. every universe asset has complete data over the whole range.

A "started" lock is written before computing, so a crash cannot be retried for free.

### 6. Check the recorded test result without re-running it
The real test run has already been done; `locks/test_run.json` is its record. To verify that the published tables are the
ones that run produced, compare hashes instead of running it again:

```bash
sha256sum quant/reports/test/metrics.csv        # must equal "metrics_sha256" in quant/locks/test_run.json
```
Running the test window again is not a reproduction of a one-shot test: it needs `--allow-rerun`, and the lock will say so.

### 7. Export fixtures for the C# parity tests (TRAIN only)
```bash
python backend_py/scripts/export_golden.py       # rewrites quant/golden/*; the test window is never read
dotnet test backend/PortfolioTracker.slnx
```

### Optional: rebuild the data from a database
Only needed to refresh or extend the data; it changes the hashes, so the locks and reports would have to be redone.
The scripts read the Postgres container through `docker exec` (`--container` to change); no credentials are stored in this repo.

```bash
python backend_py/scripts/export_prices.py       # price_history (read-only) -> data/prices_raw.csv
python backend_py/scripts/clean_prices.py        # -> data/prices.csv + MANIFEST.sha256
python backend_py/scripts/fetch_benchmarks.py    # TDEX.BK from Yahoo Finance -> data/benchmark.csv
python backend_py/scripts/fetch_gold_th.py       # gold bar history -> data/gold_th.csv (slow by design, pauses between months)
python backend_py/scripts/import_gold_to_db.py   # dry-run by default; --apply --container X --confirm-db NAME writes to a DB
```

## Reading the results

- `reports/<stage>/metrics.csv`: Sharpe, MDD, VaR/ES 95% (daily), turnover, worst calendar year, years over the 25% cap, days in cash.
- `limit_check.csv` (test): whether each method breached the locked MDD / VaR / ES limits; `overlay_exit_events` counts kill-rule exits.
- `costs.csv`: final NAV at zero, 1× (20 bps per side) and 2× cost, and the break-even cost (blank = loses even at zero cost).
- `dsr.csv`: Deflated Sharpe with the trial count taken from `locks/trials.jsonl`; `shift_test.csv`: the look-ahead check (trade one more day late).
- `risk_contribution.csv`, `tracking_error.csv`, `calendar_years.csv`: the Theme A extras.

`build_summary.py` writes `SUMMARY.md|html` (train) and `SUMMARY_TEST.md|html`; the committed train summary is kept under the name
`SUMMARY_TRAIN.*`.

## Things to keep in mind

- **Hindsight:** the universe is the stocks held today. Names that were dropped or delisted are missing, which flatters the results.
- **Short windows:** about 463 usable train days and 517 test days, so limits and Sharpe ratios are uncertain.
- **The kill rule never fired** in train or in test, so the runs show that its logic is correct (unit and parity tests), not that it protects.
- **Momentum tilt** is not one of the methods in the thesis; it is reported but not counted as support for it. It is included in the
  Deflated Sharpe trial count.
- The app pages use the stocks held now, so their numbers differ slightly from the locked tables.
- Only public market data is used here; do not add personal data (balances, account numbers, e-mail) to this folder.
