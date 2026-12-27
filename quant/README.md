# quant — data and config for the PortRisk project

- `data/prices.csv` — adj_close (THB), wide, filled non-trading days dropped; `MANIFEST.sha256` holds its hash.
  `prices_raw.csv` is the unfiltered export. Source: the app's `price_history` table (public market data).
- `config/holdings.local.csv` — real weights (%), git-ignored (disclosure not yet decided).
- Run order and commands: see `backend_py/README.md`. The training window is a parameter and is NOT locked yet.
