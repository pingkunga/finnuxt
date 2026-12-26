# backend_py — Python side of the PortRisk project

Plumbing and descriptive measures only (loader, returns, lag, vol, MDD, risk contribution, calendar-year returns).
The research methods themselves (e.g. ERC, historical VaR/ES) are the author's own work and are not implemented here.

```
python -m unittest discover -s backend_py/tests -v          # tests (stdlib unittest)
python backend_py/scripts/export_prices.py                  # DB (read-only) -> quant/data/prices_raw.csv
python backend_py/scripts/clean_prices.py                   # -> quant/data/prices.csv + MANIFEST.sha256
python backend_py/scripts/export_holdings.py --as-of YYYY-MM-DD   # weights only -> quant/config/holdings.local.csv (git-ignored)
python backend_py/scripts/describe_portfolio.py --train-start YYYY-MM-DD --train-end YYYY-MM-DD
```
Scripts that touch the DB use `docker exec` into the Postgres container (default `ptbackfill-db-1`, `--container` to change);
no credentials are stored in this repo. Everything after `clean_prices.py` reads only the CSV files.
Conventions: simple daily returns, 252-day annualisation, sample std (ddof=1). Python 3.12, see `requirements.txt`.
