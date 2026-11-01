# CLAUDE.md

Guidance for Claude Code when working in this repository.

## ⛔ Hard Rule: Never commit or push — the human does that

- **Never run `git commit`, `git push`, `git init` (as part of a commit flow), or any command that creates or publishes a commit**, on your own initiative — even if the user says "save this", "commit this", or seems to be in a hurry. Only the user (คน) performs commits and pushes.
- This is stricter than the normal "ask before risky git actions" default: do **not** treat a prior approval as blanket authorization. Confirm explicitly, per action, every time — and even after confirmation, prefer to stage/prepare and let the user run the actual `commit`/`push` themselves.
- Read-only git commands are fine to run freely: `git status`, `git diff`, `git log`, `git show`, `git branch` (listing).
- This applies once the project becomes a git repository. As of this writing the folder has **no `.git`** yet — do not run `git init` or any commit either, without the user asking for it explicitly and doing it themselves.

## Rebuild status (2026-10-19)

The user asked for a **from-scratch rebuild in `FinNuxtV2`** as **vertical slice architecture** (backend *and* frontend), scoped to the "Simple Core" in PRD §1.1: Auth, Portfolio/Asset, Update Entry + History, Dashboard, Excel Import. Advanced features (F5, F6, F7b/c, price series) are not rebuilt yet. `D:\NET_LAB\FinNuxtNet` holds the older implementation — reference only, never modify. The "What exists so far" list below describes that older codebase, not `FinNuxtV2`, until the rebuild catches up. Architecture rules: PRD §2.1. Frontend rule: `app/features/<feature>/` may import only from `app/shared/`, never from another feature; `pages/` stay thin.

## Project overview

**Portfolio Tracker** — a personal finance web app that replaces a manual, Excel-based monthly portfolio tracker (brokers, banks, gold savings, crypto, RMF/SSF/LTF funds, etc.). The app keeps the same manual-entry workflow the user already trusts, but adds dashboards, history, and automatic calculations on top.

**Current status: Phase 1 in progress (git repo exists now — the hard rule
above still applies: never commit/push).** What exists so far:

- `doc/PRD-Portfolio-Tracker-v2.md` — the full PRD (Thai), source of truth for product decisions.
- `doc/portfolio-tracker-schema.sql` — the matching PostgreSQL DDL (schema **v8**, migrated — `price_series`, `price_history`, `backtest_scenarios`, `assets.price_series_id`, `v_asset_own_prices` are live in the local dev DB as of 2026-09-17).
- `doc/backtest-research.md` — research + methodology behind F7 (Backtest & Performance). Read it before touching anything backtest/price-history related.
- `doc/handoff*.md` — per-session handoff notes (what was built, what was tested, what's deferred). Newest first when in doubt.
- `frontend/` — Nuxt 4 + Nuxt UI 4 SPA (bun). Real pages for F1 (Portfolios CRUD + hard delete), F2 (Update Entry as an Excel-like grid + `/update/history`), F3 (Dashboard). F4–F6 are still empty-state stubs.
- `backend/` — ASP.NET Core (.NET 10) Web API, Clean Architecture + vertical slices. Auth (JWT + refresh tokens), F1 CRUD, F2 Adjust, transaction list/delete, F3 dashboard endpoints all work. Excel import wizard (rest of F1) and F4–F6 are not built.
- **F7a (Actual Performance Analytics) + price data ingestion are built** (2026-09-17, Phase 2a): external cash-flow tagging in Update Entry, `GET /api/dashboard/performance` (TWR/CAGR/XIRR/max drawdown/calendar-year returns, `Application/Common/Finance/`), a Yahoo Finance fetcher, CSV price import, and `/api/price-series/*` CRUD — all with backend unit tests (`backend/tests/PortfolioTracker.Application.Tests/`) and verified against the running app + Postgres. **F7b/F7c (the backtest engine, `/backtest` page, saved scenarios) are still design-only** — see roadmap below (2b/2c).

Treat the PRD and schema as authoritative rather than improvising alternative designs.

## Planned architecture

| Layer | Technology |
|---|---|
| Frontend | Nuxt 4 + Nuxt UI 4, **SPA mode** (no SSR — app is behind login) |
| Package manager (frontend) | **bun** — use `bun install` / `bun run dev` etc. in `frontend/`, not npm/pnpm/yarn |
| Charts | ECharts via `vue-echarts` (pie, line, bar) |
| Backend | ASP.NET Core Web API (.NET 10) |
| ORM | Entity Framework Core, code-first migrations |
| Database | PostgreSQL (chosen over SQLite for decimal precision + multi-user support) |
| Auth | ASP.NET Identity + JWT (15-min access token + refresh token) |

Don't substitute these choices (e.g. swap Nuxt for another framework, or Postgres for SQLite/MySQL) unless the user asks — they were deliberate decisions in the PRD.

## Backend architecture

`backend/` follows Clean Architecture — `Domain → Application → Infrastructure → Api`,
dependency direction inward only — with `Application` organized as **vertical
slices** by feature (`Application/Features/<Feature>/<UseCase>/`), not by
technical layer. Full breakdown of the current structure:
`doc/handoff20260728.md` (scaffold, auth, restructure) and
`doc/handoff20260729.md` (F1 CRUD + a critical query-filter bug fix).

- **No mediator** (no MediatR, no hand-rolled dispatcher) — controllers inject
  each slice's handler class directly via DI and call `.Handle(...)`.
  **Deferred, not rejected** — MediatR-style pipeline behaviors (uniform
  validation/logging/transaction wrapping across every handler) become worth
  it once there are many more use cases than the current 4 (Auth). If
  revisited, check MediatR's licensing first — it started requiring a
  commercial license for some usage tiers starting 2025.
- Handlers return the success value directly and throw
  `PortfolioTracker.Application.Common.Exceptions.*` on known failure paths;
  one `GlobalExceptionHandler` (Api) maps exception → HTTP status. No
  `Result<T>` type — not worth the abstraction yet for a handful of failure
  cases per handler.
- **⚠️ User-scoped `HasQueryFilter` calls MUST be defined directly in
  `AppDbContext.OnModelCreating`, referencing `AppDbContext`'s own
  `currentUserService` field — never inside a separate
  `IEntityTypeConfiguration<T>` class**, even one that takes
  `ICurrentUserService` via its own constructor. EF Core only re-evaluates a
  query filter's captured value per request when it's a member access on the
  `DbContext` instance itself; through a separate object it gets baked in as
  a constant the first time each query shape compiles and reused for every
  later request — a real cross-user data leak, found and fixed 2026-07-29
  (see `doc/handoff20260729.md` §1 for the full root-cause writeup and how it
  was confirmed via EF Core SQL logging). All 5 filters live in
  `AppDbContext.cs` today; keep any new ones there too.

## Domain model

`User → Portfolio → Asset → Transaction / Position`

- **Transaction** is the append-only source of truth for all activity.
- **Position** is an upserted daily summary row per asset (sparse, carry-forward semantics — not written every day, just when it changes).
- **dividend_events** auto-generates dividend/interest income entries.

Key tables (see `doc/portfolio-tracker-schema.sql` for exact DDL): `users`, `portfolios`, `assets`, `transactions`, `dividend_events`, `positions`, plus views `v_current_positions`, `v_portfolio_timeline`, `v_cumulative_contributions`, `v_tax_lots`.

## Key business rules

- All money math **must use `decimal`**, never `double`/`float` — precision matters for financial calculations (Net Worth, Unrealized G/L, Liquidity Ratio, etc. — formulas are in the PRD §4-5). This includes the backtest/performance engine (`Application/Common/Finance/`, `RateMath.cs`): every cash-flow amount and every money-shaped result stays `decimal` end to end. The one allowed exception is a *rate* root-search (XIRR) or a *ratio* computation (CAGR's fractional power, volatility's sqrt) — those are unitless, have no `decimal` equivalent of `Math.Pow`/`Math.Sqrt` in .NET, and may use `double` internally as long as the amounts going in and the rate coming out stay `decimal`.
- Single-tenant per user in Phase 1: enforce via EF Core global query filters on `UserId`. Every query must be scoped to the authenticated user.
  - **The one designed exception** (schema v8): `price_series` / `price_history` are shared reference data. `price_series` gets a filter of `OwnerUserId == null || OwnerUserId == currentUser` (still defined in `AppDbContext.OnModelCreating`). `backtest_scenarios` is user-scoped like the other five tables.
  - Keyless views (`v_*`) never get the automatic filter — every handler querying one must add `.Where(x => x.UserId == currentUser)` itself (see `doc/handoff20260729.md` §6 for the bug this caused).
  - **FinNuxtV2 variant (2026-11):** `price_history` here is keyed `(symbol, price_date)` with no `price_series` parent. It is shared public market data with no user column and no query filter; it is reached only via the `Ticker` of the caller's own (filtered) `Asset` (`SyncPricesHandler`, `SuggestPricesHandler`, `GetAssetHistoryHandler`); only `THB` rows (`currency` column) are ever surfaced, via `PriceLookup` — never query it with a client-supplied symbol.
  - **`price_history` has no user column at all** — it is reached only by first loading its owning `price_series` (which *is* filtered, 404s if not visible), never by querying `price_history` directly with a client-supplied `seriesId`. This "gate via parent" pattern is a third tenancy shape alongside the two above — get the parent lookup right before touching the child table.
- Never log money values.
- HTTPS enforced everywhere auth/money data flows.

## Roadmap phases (don't build ahead of the current phase without asking)

- **Phase 1 — Manual Core**: Portfolio/Asset CRUD, Excel import wizard, event-driven "Update Entry" (Adjust-first) screen, Dashboard (Net Worth, allocation pie, net worth line chart, top movers), manual price updates, maturity/tax planner (LTF/SSF/RMF/bonds), dividend generator.
- **Phase 1.5 (deferred, out of Phase 1 scope)**: full Buy/Sell transaction UI with realized-gain reporting.
- **Phase 2 — Price Data + Backtest** (renamed 2026-09-17; PRD §8, F7, §3.7):
  - **2a**: `price_series`/`price_history` tables + migration, price CSV import wizard, Yahoo `.BK` fetcher, external cash-flow field in Update Entry (writes `Deposit`/`Withdraw` alongside `Adjust`), **F7a** actual-portfolio performance (TWR + XIRR + drawdown).
  - **2b**: backtest engine (custom, `decimal`, monthly bars — no external library) + **F7b** strategy backtest + **F7c** counterfactual on own contribution history + `/backtest` page + saved scenarios.
  - **2c**: SEC fund NAV / Bitkub / Gold Traders fetchers + daily `BackgroundService` (the original "auto price" goal).
- **Phase 3 — LLM-based insights** / rebalance suggestions / explain backtest results.

Other explicit out-of-scope items for Phase 1: multi-currency conversion, native mobile app.

## Working conventions

- Since there's no code yet, if asked to scaffold the project, follow the stack table above and the domain model/schema exactly rather than inventing a different structure.
- Treat `doc/PRD-Portfolio-Tracker-v2.md` and `doc/portfolio-tracker-schema.sql` as the specs to consult before making architectural or schema decisions — update them if the user asks for a design change, rather than letting code and docs drift apart.
