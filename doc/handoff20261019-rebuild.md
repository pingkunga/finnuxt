# Handoff 2026-10-19/20 — Simple Core rebuild (vertical slice)

## Done
- **Docs:** PRD §1.1 (Simple Core + UX principles), §2.1 (vertical slice architecture), roadmap Phase 0; AGENTS.md "Rebuild status".
- **Backend** (`backend/`, .NET 10, Clean Architecture, no mediator): slices `Auth`, `Portfolios`, `Assets`, `UpdateEntry`, `Transactions`, `Dashboard`, `Import` under `Application/Features/<Feature>/`. EF migration `InitialCreate` (core tables only: users, refresh_tokens, portfolios, assets, transactions, positions). User-scoped `HasQueryFilter` live in `AppDbContext.OnModelCreating`.
- **Frontend** (`frontend/`, Nuxt 4 + Nuxt UI 4, bun, SPA): `app/features/{auth,portfolios,update-entry,dashboard,onboarding}` + `app/shared` + thin `pages/`.
- **Config:** API `http://localhost:5100`; Nuxt falls back to port 3001 if 3000 is busy, so set `Cors__Origins__N` accordingly. DB via `ConnectionStrings__Default`; `appsettings.json` has a `CHANGE_ME` password placeholder.

## Verified
- curl against the running API with 2 users: register/login/dup/bad-login, CRUD, save (explicit value, qty×price, partial carry-forward, unknown asset), dashboard (summary/allocation/history/movers), tenant isolation (user B sees nothing, 404 on A's asset), delete with later-entries count, CSV preview/commit/idempotent re-commit, malformed JSON → 400.
- Browser (Chrome): register → first-run onboarding → add account+asset modal → Update grid (type value, sticky save bar, save, stale badge → "วันนี้") → dashboard (Net Worth, line, pie) → history page → import page renders.

## NOT verified / deferred
- **Not tested in browser:** CSV file upload in the import wizard (API tested), delete in History, "copy latest" button, advanced columns toggle, Enter-key navigation, mobile layout, dark mode.
- **No automated tests** (no `backend/tests` content). Add handler tests next.
- Refresh-token flow only exercised via API code path, not by letting a token expire.
- Edit-in-place of an old entry (History) is not built — only delete. Deleting a back-dated entry doesn't cascade (shows count).
- "External cash in/out" column, F4–F7 are not rebuilt (Advanced, PRD §1.1).
- `nuxt typecheck` is unusable (vue-tsc vs TypeScript 6); verified with `nuxt build` only.
- Verification used a throwaway Postgres cluster in the scratchpad (port 5543); your own cluster at `D:\1Tools\pgsql18` was not touched.
- Nothing committed (repo rule).
