# Plan: Gold savings (ออมทอง) — monthly purchase entry + `gold_purchases` table

## Context
Monthly gold saving (pay 3,500 THB at 66,370 THB/baht-weight => 0.8039 g) is currently computed outside the app and typed into the
Update grid as Quantity / Avg Cost / Price. Findings: trade flow takes qty+price only (no amount), no baht-weight<->gram factor
(15.244 g) exists, Buy sets `Amount = qty*price + fee` (can miss the exact 3,500), PRD §3.5 Gold Widget is not built.
Decisions (user): **separate `gold_purchases` table**; **store grams, show price per baht-weight**.
Note: this deliberately goes beyond the PRD lot decision ("lots derived from transactions") — `gold_purchases` is the receipt record;
the Buy `Transaction` + `Position` remain the financial source of truth so lots/positions/dashboard keep working unchanged.

## Data model (schema v-next; update `doc/portfolio-tracker-schema.sql` + PRD §3.5 in the same change)
`gold_purchases`: id, user_id, asset_id (FK, must be a GoldSaving asset), purchase_date, amount_paid numeric(18,2),
price_per_baht numeric(18,2), grams numeric(18,4) (= amount / price * 15.244, stored), external_ref text null (e.g. OB2610000784,
unique per user when set), transaction_id (FK to the Buy txn it created), note, created_at.
- Constant `GoldWeight.GramsPerBaht = 15.244m` in `Application/Common/` (one place); all decimal.
- Tenancy: user-scoped `HasQueryFilter` defined **directly in `AppDbContext.OnModelCreating`** (not in an IEntityTypeConfiguration). EF migration + index (user_id, asset_id, purchase_date).

## Backend — new slice `Application/Features/Gold/` (handlers injected directly, throw Application exceptions)
- `AddGoldPurchase` (amount, price_per_baht, date, external_ref?, asset_id): validate asset is GoldSaving & owned, amount>0, price>0, dedupe on external_ref;
  compute grams; create Buy transaction with `Amount = amount_paid` exactly (Quantity=grams, Price=amount/grams, Fee 0), update/upsert Position
  (Quantity, AverageCost via existing `LotMath`, Price kept, MarketValue = grams * latest per-gram price) by **reusing the trade planning in
  `UpdateEntryHandlers.PlanTradeAsync` (l.153-202)** — extract/extend it with an optional explicit `TradeAmount` rather than duplicating lot logic.
  Keep its rule that trades cannot predate the latest trade (backfill must go in date order).
- `ListGoldPurchases`, `DeleteGoldPurchase` (deletes the linked transaction and recomputes position like existing delete in `Features/Lots`/history),
  `GetGoldSummary`: total paid, total grams, avg price per baht-weight (= total paid / total grams * 15.244), market price per baht-weight
  (latest Position.Price * 15.244), market value, gain THB and %.
- Endpoints in `Api/Endpoints/Endpoints.cs`: `/api/gold/purchases` (GET/POST/DELETE), `/api/gold/summary`.
- Opening balance: existing Excel totals (388,000 THB / 218.3210 g) enter as the opening position via the existing Update grid / CSV import
  (opening lot); monthly buys then go through `AddGoldPurchase`.

## Frontend — new feature `app/features/gold/` (imports only from `app/shared/`; thin `pages/gold.vue`)
- `GoldView.vue`: summary cards (เงินออมสะสม, น้ำหนักสะสม กรัม, ราคาเฉลี่ย/บาททอง, ราคาตลาด/บาททอง, กำไร), purchase table, delete.
- `GoldPurchaseForm.vue`: inputs date, amount (default 3,500), price per baht-weight, optional order ref; live preview of grams ("0.8039 g") using the same formula.
- `composables/useGold.ts`; i18n keys in `i18n/locales/{th,en}.json`; nav entry.
- Update grid: for GoldSaving rows Quantity/AvgCost come from purchases (carry-forward); user only enters market price (optionally per baht-weight, converted to per-gram).

## Tests (`backend/tests/PortfolioTracker.Application.Tests/`)
- grams formula (3,500 / 66,370 * 15.244 = 0.8039), exact Amount=3,500, two-month accumulation avg price, duplicate external_ref rejected,
  delete recomputes position, cross-user isolation of `gold_purchases`, summary gain.

## Verification
- `dotnet test`; run migration against local Postgres; run app: add the two example purchases (02/09 3,500 @68,000 => 0.7846 g? check rounding vs
  statement 0.7846; 02/10 3,500 @66,370 => 0.8039 g); confirm summary, Update grid carry-forward, Dashboard net worth/cost unchanged in shape.
- Note: the statement's grams may use bank rounding — verify the formula reproduces both statement rows; if not, allow overriding grams in the form.
- No git commit/push (hard rule).
