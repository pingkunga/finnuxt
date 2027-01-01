# backend_py — Python side of the portfolio risk research

Reference implementation of the research, and the source of the golden values the C# code is tested against.
Step-by-step instructions to reproduce the results are in [`../quant/README.md`](../quant/README.md).

```
quant_py/
  methods.py       hand-written historical VaR/ES and ERC weights (cross-checked against numpy/scipy in reference.py)
  strategies.py    equal, inverse-vol, ERC, min-variance (FISTA), momentum tilt, weight caps
  walkforward.py   monthly rebalance engine: lag, costs, turnover, kill rule, point-in-time universe
  baselines.py     60/40 mixes and buy-and-hold baselines
  metrics.py, stats.py, research.py   descriptive measures, Deflated Sharpe, break-even cost, report tables
  loader.py        prices, simple returns, lag, universe selection
scripts/           run_train.py, run_test_once.py, build_summary.py, export_golden.py, data export/fetch helpers
service/           small HTTP sidecar (numpy/scipy) used by the app's Risk page as one of three calculation engines
tests/             unit tests (stdlib unittest)
```

```
python -m unittest discover -s backend_py/tests -v          # tests
python backend_py/scripts/export_prices.py                  # DB (read-only) -> quant/data/prices_raw.csv
python backend_py/scripts/clean_prices.py                   # -> quant/data/prices.csv + MANIFEST.sha256
python backend_py/scripts/export_holdings.py --as-of YYYY-MM-DD   # weights only -> quant/config/holdings.local.csv (git-ignored)
python backend_py/scripts/describe_portfolio.py --train-start YYYY-MM-DD --train-end YYYY-MM-DD
```
Scripts that touch the DB use `docker exec` into the Postgres container (default `ptbackfill-db-1`, `--container` to change);
no credentials are stored in this repo. The research runs (`run_train.py`, `run_test_once.py`) read only the CSV files under `quant/`.
Conventions: simple daily returns, 252-day annualisation, sample std (ddof=1). Python 3.12, see `requirements.txt`.
