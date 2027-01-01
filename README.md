# Portfolio Tracker (V2)

A personal finance web app that replaces a manual Excel portfolio tracker. The pitch:

> **Set up once → update your balances monthly in one table → see your Net Worth.**

This folder is a from-scratch rebuild, organised as **vertical slice architecture** on both backend and frontend. It started as the "Simple Core" and now also includes gold savings, market-price sync, and the Risk and Research pages (see [Status](#status)).

## Features

| Area | What it does |
|---|---|
| **Auth** | Register / login with JWT access token (15 min) + rotating refresh token |
| **Accounts & assets** | Create accounts (bank, broker, crypto…) and the assets inside them. A guided modal can create an account and its first asset together |
| **Update Entry** | Excel-like grid: type only the rows that changed, blank cells carry the latest value forward, "copy latest" button, Enter-key navigation, stale-row badges, sticky save bar. Quantity/price/average-cost columns sit behind a toggle |
| **History** | Per-asset list of past entries with change vs. previous; delete a wrongly entered row (reports how many later entries may be affected) |
| **Dashboard** | Net Worth, change vs. last month, unrealized gain, projected annual income, net-worth line chart, allocation donut, top movers, stale-asset warning |
| **Onboarding & Import** | First-run 3-step guide; CSV import wizard with preview, error report and idempotent commit |
| **Market prices** | Sync public daily prices (Yahoo `.BK`) into shared `price_history` (THB only) and suggest prices for a date in Update Entry |
| **Gold savings** | Buy/sell lots for gold assets with a summary per asset |
| **Risk** (`/risk`) | Risk of your own stock holdings over a date range you choose: volatility, max drawdown, VaR/ES (95%), risk contribution, equal-risk-contribution weights. The calculation can run in the C# engine or the Python sidecar, and the two are cross-checked |
| **Research** (`/research`) | Exploratory walk-forward comparison of weighting methods (equal, inverse-vol, ERC, min-variance) against baselines after trading costs, with Deflated Sharpe and cost sensitivity. Returns percentages and ratios only, no money amounts. Limits you set are stored in your browser. It is research, not investment advice |

## Tech stack

- **Backend:** ASP.NET Core Web API (.NET 10), Entity Framework Core, PostgreSQL, JWT. No mediator: endpoints inject each slice's handler directly.
- **Frontend:** Nuxt 4 + Nuxt UI 4 in SPA mode, bun, ECharts (`vue-echarts`).
- **Python sidecar** (`backend_py/`, service `quant-py`): numpy/scipy calculations, internal network only, no database access. Optional: if it is down, only the Python engine is reported as unavailable.
- All money math uses `decimal`. Rates and ratios may use `double`.

## Architecture

```
backend/src/
  PortfolioTracker.Domain          entities, enums
  PortfolioTracker.Application     Features/<Feature>/…  (request, handler, DTOs per use case)
                                   Common/ (exceptions, ports)
  PortfolioTracker.Infrastructure  AppDbContext, EF migrations, JWT, password hashing
  PortfolioTracker.Api             minimal-API endpoints (one group per feature), error handler

frontend/app/
  features/{auth,portfolios,update-entry,dashboard,onboarding,risk,research}/
        components/  composables/
  shared/            useApi, useSession, formatters
  pages/             thin route files that pick a feature view

backend_py/          Python sidecar and research scripts (quant_py, scripts, tests)
quant/               Pinned research data, locked config and limits, reports, golden values
```

Rules:
- Dependencies point inward: `Domain ← Application ← Infrastructure ← Api`.
- A handler never calls another feature's handler. Shared code goes in `Common`.
- Handlers return the result and throw `Application.Common.Exceptions.*`; `GlobalExceptionHandler` maps them to HTTP status codes.
- **User-scoped `HasQueryFilter` must be defined in `AppDbContext.OnModelCreating`**, referencing the context's own `currentUserService` field. Defining it in a separate configuration class leaks data between users (see `AGENTS.md`).
- Frontend features may import only from `shared/`, never from each other.

## Data model

`User → Portfolio (account) → Asset → Transaction / Position`

- **Transaction** is the event log. Update Entry writes one `Adjust` transaction per saved row.
- **Position** is a sparse daily summary per asset, upserted on `(asset, date)`. Current state is the latest position; Net Worth at a date is the sum of each asset's latest position on or before that date.
- Blank fields mean "carry forward the latest value", never "clear".

The full spec is in [`doc/PRD-Portfolio-Tracker-v2.md`](doc/PRD-Portfolio-Tracker-v2.md) and the target schema in [`doc/portfolio-tracker-schema.sql`](doc/portfolio-tracker-schema.sql). Only the core tables (users, refresh_tokens, portfolios, assets, transactions, positions) are migrated here.

## Running locally

Prerequisites: .NET 10 SDK, bun, PostgreSQL.

```bash
# 1. Backend (http://localhost:5100)
cd backend
export ConnectionStrings__Default="Host=localhost;Port=5432;Database=portfolio_v2;Username=postgres;Password=<your password>"
export Cors__Origins__0=http://localhost:3000     # add the port Nuxt actually uses
dotnet run --project src/PortfolioTracker.Api
# In Development, Database:MigrateOnStartup applies migrations automatically.

# 2. Frontend (http://localhost:3000)
cd frontend
bun install
bun run dev
```

Notes:
- Create the database first (`createdb portfolio_v2`).
- The API base URL defaults to `http://localhost:5100`; override with `NUXT_PUBLIC_API_BASE`.
- Nuxt moves to the next free port if 3000 is taken. Add that origin to `Cors__Origins__N`.
- `appsettings.Development.json` contains a development-only JWT key. Set `Jwt__Key` for any real deployment.
- Add a migration: `dotnet ef migrations add <Name> -p src/PortfolioTracker.Infrastructure -s src/PortfolioTracker.Api -o Persistence/Migrations`

## Run with Docker

Everything (PostgreSQL, API, web UI) builds and runs from the `deploy/` folder. Only the web UI is published; the API and database stay on the internal network. nginx serves the built SPA and proxies `/api/` to the backend, so no CORS is involved.

```bash
cp deploy/.env.example deploy/.env      # then set POSTGRES_PASSWORD and JWT_KEY (32+ chars: openssl rand -base64 48)
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up --build -d
# open http://localhost:8080
```

- Migrations are applied automatically when the API starts.
- Data lives in the `pgdata` volume: `down` keeps it, `down -v` deletes it.
- Compose refuses to start if `POSTGRES_PASSWORD` or `JWT_KEY` is missing. `deploy/.env` is git-ignored.
- The frontend build downloads the Noto Sans Thai font, so the image build needs internet access.
- Change the host port with `WEB_PORT` in `deploy/.env`.

| File | Role |
|---|---|
| `deploy/docker-compose.yml` | `db` (postgres:18), `api` (.NET), `web` (nginx + SPA) with healthchecks |
| `deploy/backend.Dockerfile` | Multi-stage .NET 10 publish, runs as non-root |
| `deploy/frontend.Dockerfile` | bun + `nuxt generate`, served by nginx |
| `deploy/nginx.conf` | SPA fallback, `/api/` proxy, asset caching |

## CSV import format

One row per asset per date. Required columns: `date, account, asset, value`. Optional: `category, quantity, price, total_cost` (legacy `average_cost` is still accepted and converted to a total).

```csv
date,account,asset,value,category
2026-01-28,SCBS,Stock port,100000,StockPort
2026-02-28,SCBS,Stock port,108500,StockPort
```

Dates use `yyyy-MM-dd`. Unknown accounts and assets are created. Re-importing overwrites the same asset and date instead of duplicating. The wizard has a downloadable sample.

## API overview

All routes except auth require a bearer token.

| Route | Purpose |
|---|---|
| `POST /api/auth/register · login · refresh`, `GET /api/auth/me` | Authentication |
| `GET/POST /api/portfolios`, `PUT/DELETE /api/portfolios/{id}` | Accounts |
| `GET/POST /api/assets`, `PUT/DELETE /api/assets/{id}`, `GET /api/assets/{id}/history` | Assets and their history |
| `GET/POST /api/update-entry` | Load the grid / save changed rows |
| `DELETE /api/transactions/{id}` | Delete an entry |
| `GET /api/dashboard/summary · allocation · history · top-movers` | Dashboard data |
| `POST /api/import/preview · commit` | CSV import |
| `POST /api/price-history/sync`, `GET /api/price-history/suggest` | Sync public prices for your tickers / suggest prices for a date |
| `GET/POST/PUT/DELETE /api/gold/purchases`, `GET /api/gold/summary` | Gold savings lots and summary |
| `GET /api/risk` | Risk metrics for your stock holdings (`engine` = C# or Python) |
| `GET /api/research/walkforward` | Walk-forward comparison of weighting methods (percentages and ratios only) |

## Status

**Verified:** the API end to end with two users (including tenant isolation, carry-forward, import idempotency) and the main browser flow: register → first-run guide → add account → enter a balance → dashboard → history and import pages.

**Tests:**
- Backend: `dotnet test backend/PortfolioTracker.slnx` (xUnit). It includes cross-checks of the risk and walk-forward maths against the Python engine and MathNet.
- Python: `python -m unittest discover -s backend_py/tests -v`.
- Frontend: no automated tests.

**Research and reproduction:** the walk-forward study (data, locked limits, one-shot test result, how to reproduce) is documented in [`quant/README.md`](quant/README.md). Its result is weak and is not a recommendation to trade.

**Not yet done or tested:**
- Not exercised in a browser: CSV file upload, History delete, "copy latest", Enter-key navigation, mobile layout, dark mode.
- History can delete but not edit entries. Deleting or editing back-dated entries does not recalculate later positions (the UI reports how many are affected).
- Deferred features (still designed in the PRD): external cash-flow tagging, price series and other fetchers (funds, crypto), maturity/tax planner, dividend generator, performance analytics (TWR/XIRR), backtest engine.
- The Risk and Research pages cover stocks only. Funds, gold and cash are not included, and Research limits are stored per browser, not on the server.
- `nuxt typecheck` is unusable (vue-tsc does not support TypeScript 6); `nuxt build` is the check used.

## Docs

- [`doc/PRD-Portfolio-Tracker-v2.md`](doc/PRD-Portfolio-Tracker-v2.md): product spec (Thai); §1.1 Simple Core and §2.1 architecture are the current direction
- [`doc/portfolio-tracker-schema.sql`](doc/portfolio-tracker-schema.sql): full target schema
- [`doc/handoff20261019-rebuild.md`](doc/handoff20261019-rebuild.md): what this rebuild covers and what was verified
- [`quant/README.md`](quant/README.md): research data, locked config, reports and step-by-step reproduction
- [`backend_py/README.md`](backend_py/README.md): Python sidecar and research scripts
- [`AGENTS.md`](AGENTS.md): working rules for AI assistants. Never commit or push on the user's behalf.
- Older handoffs and `doc/backtest-research.md` describe the earlier implementation in `D:\NET_LAB\FinNuxtNet`, kept for reference.


