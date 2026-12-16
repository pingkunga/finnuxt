# PRD: Personal Portfolio Tracker (v2)

> ปรับปรุงจาก PRD v1 โดยอ้างอิงโครงสร้างข้อมูลจริงจาก Excel ที่ใช้งานอยู่ — โมเดลปัจจุบัน: Portfolio → Asset → Transaction/Position (v4)

---

## 1. Vision & Problem Statement

ปัจจุบันติดตามพอร์ตการลงทุนทั้งหมดผ่าน Excel โดยจดมูลค่าทุกบัญชีเป็นรายเดือน (Snapshot ณ วันที่ ~28 ของเดือน) ครอบคลุมสินทรัพย์หลากหลายประเภทกระจายอยู่หลายสถาบัน ปัญหาของ Excel คือ:

- สูตรคำนวณกระจัดกระจาย แก้แล้วพังง่าย
- ดูแนวโน้มย้อนหลัง (Time Series) ลำบาก ต้อง scroll หาแต่ละเดือน
- ข้อมูลพิเศษ เช่น cost basis ของ RMF รายปีซื้อ / วันครบกำหนด LTF ถูกจดเป็น comment ไม่มี structure
- ใช้งานบนมือถือไม่ได้จริง

**เป้าหมาย:** Web App ที่ replicate workflow เดิม (กรอกมือรายเดือน) แต่ให้ Dashboard, ประวัติ และการคำนวณอัตโนมัติ โดยไม่เพิ่มภาระการกรอกข้อมูล

### 1.1 Simple Core (แก้ 2026-10-19) — หลักการ "อธิบายให้รุ่นพี่ฟังได้ใน 1 นาที"

> **ตั้งค่าครั้งเดียว → อัปเดตยอดรายเดือนในตารางเดียว → ดู Net Worth**

โค้ดถูกสร้างใหม่ใน `FinNuxtV2` โดยทำเฉพาะ **Simple Core** ก่อน: Auth, Portfolio/Asset, Update Entry (+History), Dashboard, Excel Import. ฟีเจอร์ **Advanced (opt-in, ยังไม่สร้างใหม่)**: F5 Tax Planner, F6 Dividend, F7b/F7c Backtest, Price Series/fetcher (2c) — โครงสร้างข้อมูลและ design ใน doc ยังอยู่ครบ (โค้ดเดิมใน `FinNuxtNet` ใช้อ้างอิงได้) แต่ไม่โผล่ใน UI หลัก

**UX Principles**
1. **ภาษาคน:** ใช้ "ผลตอบแทน" แทน TWR/XIRR (ชื่อทางการอยู่ใน tooltip), "อัปเดตยอด" แทน Adjust, "บัญชี/ที่เก็บเงิน" = Portfolio, "สินทรัพย์" = Asset. ไม่แสดง Buy/Sell/Adjust ในเส้นทางหลัก
2. **เห็นประโยชน์ตั้งแต่วันแรก:** First-run empty state 3 ขั้น — (1) เพิ่มบัญชี (2) นำเข้า Excel หรือกรอกยอด (3) ดู Dashboard. การสร้าง Portfolio→Asset มี guided flow เดียว ค่าเริ่มต้น category/unit ให้เลือกได้เลย
3. **Update Entry ต้องกรอกเร็ว:** ตารางแบบ Excel, ปุ่ม "คัดลอกยอดล่าสุด" แล้วแก้เฉพาะที่ขยับ, Tab/Enter เลื่อนช่อง, บอกสถานะ "ยังไม่บันทึก N แถว" ชัดเจน, ช่อง Note (optional) อยู่ในตาราง
4. **ซ่อนความซับซ้อนไว้หลังปุ่ม "ขั้นสูง":** ช่อง "เงินเข้า/ออก (external)" ปิดเป็นค่าเริ่มต้น (ว่างได้เสมอ)
5. **Dashboard เรียงตามความสำคัญ:** Net Worth → Allocation → แนวโน้ม → Top movers; ตัวชี้วัดผลตอบแทนอยู่ในส่วนพับได้ "ผลตอบแทน"
6. **ไม่ทำลายข้อมูลเงียบๆ:** แก้/ลบรายการย้อนหลังต้องแจ้ง "มี N รายการหลังจากนี้ที่อาจได้รับผล" (ไม่ cascade อัตโนมัติ — ผู้ใช้ตัดสินใจ)

---

## 2. System Architecture

| Layer | Technology | หมายเหตุ |
|---|---|---|
| Backend | ASP.NET Core Web API (.NET 10) | REST API, จัดการ business logic ทั้งหมด |
| ORM | Entity Framework Core | Code-first migration |
| Database | **PostgreSQL** | รองรับ multi-user, `numeric` type สำหรับเงิน, JSONB สำหรับ metadata |
| Frontend | Nuxt 4 + Nuxt UI 4 | SPA mode (ไม่จำเป็นต้อง SSR เพราะเป็นแอปหลัง login) |
| Package Manager | **bun** | ใช้แทน npm/pnpm สำหรับฝั่ง frontend (Nuxt) |
| Charts | ECharts (ผ่าน vue-echarts) | Pie (allocation), Line (net worth history), Bar (monthly gain/loss) |
| Auth | ASP.NET Identity + JWT | ดูหัวข้อ 7 |

### 2.1 Code Architecture — Vertical Slice (ทั้ง backend และ frontend)

จัดโค้ดตาม **feature (use case)** ไม่ใช่ตามชนิดเทคนิค: แก้ 1 ฟีเจอร์ = แตะ 1 โฟลเดอร์

**Backend** (`Domain → Application → Infrastructure → Api`, dependency ชี้เข้าใน):
```
Application/Features/<Feature>/<UseCase>/
    <UseCase>Request.cs  <UseCase>Handler.cs  <UseCase>Validator.cs  <UseCase>Response.cs
Application/Common/   (exceptions, abstractions, สูตรการเงิน decimal)
```
- ไม่มี mediator: controller/endpoint inject handler ของ slice ตรงๆ แล้วเรียก `.Handle(...)`
- handler คืนค่าสำเร็จตรงๆ, throw `Application.Common.Exceptions.*` เมื่อล้มเหลว, `GlobalExceptionHandler` แปลงเป็น HTTP status
- handler ห้ามเรียก handler ของ feature อื่น — ของที่ใช้ร่วมกันไปอยู่ `Common`
- User-scoped `HasQueryFilter` ต้องประกาศใน `AppDbContext.OnModelCreating` เท่านั้น (ดู AGENTS.md)

**Frontend** (Nuxt 4, `app/`):
```
features/<feature>/   components/  composables/  types.ts   (auth, portfolios, update-entry, dashboard, onboarding)
pages/                ไฟล์ route บางๆ เรียกใช้ของจาก features/
shared/               useApi, UI primitives, formatters
```
- feature import ได้เฉพาะ `shared/` — ห้าม import ข้าม feature

> **แก้ไขจาก v1:** ตัดความสับสน SQLite/PostgreSQL ออก — ใช้ PostgreSQL เป็นหลักตั้งแต่แรก เพราะมีระบบ User และข้อมูลการเงินต้องการ `decimal` precision ที่จัดการง่ายกว่า ส่วนการ backup ใช้ `pg_dump` schedule แทนข้อดี "ไฟล์เดียว" ของ SQLite

---

## 3. Domain Model (หัวใจของการปรับปรุง)

จาก Excel จริงและการหารือรอบล่าสุด โมเดลข้อมูลสรุปเป็น:

```
User
 └── Portfolio        = ตัวแทนแต่ละที่ (SCBS, TTB, KTB, Bitkub, GSB, ...)
      └── Asset       = สิ่งที่ถือใน portfolio (Port Book-A, T-TSB, BTC, ออมทอง)
           ├── Transaction  = ต้นทาง/เหตุการณ์ (Buy / Sell / Deposit / Adjust) ตามวันที่
           └── Position     = ผลสรุปของ transactions ที่ถูก "บันทึกลง" ณ วันที่สนใจ
```

**แนวคิดหลัก: Transaction เป็นต้นทาง, Position เป็นผลลัพธ์ตามวันที่**
- ทุกการเปลี่ยนแปลง (ซื้อ/ขาย/ฝาก/adjust) เป็น transaction ลงวันที่
- Transaction สุดท้ายของวันจะถูกสรุปเป็น position row ของ (asset, วันนั้น): จำนวน, ต้นทุนรวม, ราคา, มูลค่า
- **สถานะปัจจุบัน = position ล่าสุดของแต่ละ asset** — ไม่มีตาราง state แยก ไม่มีตาราง snapshot แยก positions ตารางเดียวทำหน้าที่ทั้งสองอย่าง
- Sparse + carry-forward: วันไหนไม่มี event ก็ไม่มี row, Net Worth ณ วันใดๆ = Σ position ล่าสุดของแต่ละ asset ≤ วันนั้น

### 3.1 ERD (Mermaid)

```mermaid
erDiagram
    User ||--o{ Portfolio : owns
    Portfolio ||--o{ Asset : holds
    Portfolio ||--o{ Transaction : "portfolio-level txn"
    Asset ||--o{ Transaction : "Buy/Sell/Dividend/Adjust"
    Asset ||--o{ Position : "summarized as-of date"
```

### 3.2 ตารางหลัก (10 ตาราง: 6 ตาราง domain เดิม + `refresh_tokens` (auth, §7) + `price_series`/`price_history` (shared, ไม่ user-scoped — §3.7) + `backtest_scenarios` (F7))

**`users`** — Id, Email, PasswordHash, DisplayName, BaseCurrency (default THB)

**`portfolios`** — ตัวแทนแต่ละที่: Id, UserId, Name (เช่น "SCBS", "TTB", "Bitkub"), Type (`Broker` / `Bank` / `AssetMgmt` / `CryptoExchange` / `P2P` / `GoldShop` / `Other`), SortOrder, IsActive

**`assets`** — สิ่งที่ถือใน portfolio (master data — 1 แถวใน Excel = 1 asset): Id, PortfolioId, **UserId** (denormalized จาก Portfolio.UserId — ใช้เป็น EF Core global query filter โดยตรง ดู §7), Name (เช่น "Port Book-A", "T-TSB / ES-TSB", "ออมทอง GS4177"), Ticker (nullable), Category, Unit (`THB` / `Share` / `Gram` / `Coin`), YieldRatePct, MaturityDate (nullable — หุ้นกู้/LTF/สลาก), Notes, IsActive

| Category | ตัวอย่างจาก Excel |
|---|---|
| `StockPort` | บัญชีหุ้น Port Book-A/B1 (ติดตามเป็นยอดรวม หรือแตกรายหุ้นเป็นหลาย asset ก็ได้) |
| `MutualFund` | กองทุนรวมทั่วไป, กองทุน AI/Robo |
| `RMF` | T-NFRMF, TMB-ES Vietnam RMF |
| `LTF_SSF` | T-ES-GTech-SSF |
| `FixedIncome` | หุ้นกู้, ตราสารตลาดเงิน |
| `Deposit` | เงินฝากทุกธนาคาร (portfolio ธนาคาร → asset "เงินฝาก" ตัวเดียว) |
| `Crypto` | BTC ใน Bitkub |
| `GoldSaving` | ออมทอง ฮั่วเซ่งเฮง |
| `Lottery` | สลาก ธกส |
| `CashOnHand` | เงินสด |
| `P2PLending` | PeerPower |
| `PortCash` | เงินสดค้างพอร์ตหุ้น (ทำให้ยอดรวม reconcile กับหน้าจอโบรกได้เป๊ะ) |

**`transactions`** — ต้นทาง (correctable — แก้/ลบย้อนหลังได้ผ่าน API แต่ไม่ cascade recalculate position อัตโนมัติ ดู §3.3): Id, PortfolioId, **UserId** (denormalized), AssetId (nullable — รายการระดับ portfolio เช่น โอนเงินเข้า-ออก), TxnDate, Type (`Buy` / `Sell` / `Deposit` / `Withdraw` / `Dividend` / `Interest` / `Fee` / `Adjust`), Quantity, Price, Fee, Amount (นิยามต่อ Type — Adjust = MarketValue ใหม่หลังปรับ), RealizedGain, **TransferGroupId** (ผูกคู่ txn จากเหตุการณ์เดียวกัน เช่น ปันผล = Dividend + Deposit, โอนเงิน = Withdraw + Deposit), Meta (JSONB), Note, UpdatedAt (bump ทุกครั้งที่แก้)

**`dividend_events`** — ประกาศปันผล/ดอกเบี้ยสำหรับ auto-generate: Id, AssetId, **UserId** (denormalized), XdDate, PayDate, AmountPerUnit, TaxRatePct (default 10 — ดอกเบี้ยเงินฝากใช้ 15), CashAssetId (บัญชีเงินสดที่เงินเข้า), Status (`Pending` / `Generated` / `Skipped`)

**`positions`** — ผลสรุป ณ วันที่สนใจ: Id, AssetId, **UserId** (denormalized), AsOfDate, Quantity, TotalCost (ต้นทุนรวมที่ใช้จริง เป็นบาท, 18,2), AverageCost (ต้นทุนเฉลี่ยต่อหน่วยที่ใช้จริง, 18,6 — เก็บคู่กับ TotalCost; ผู้ใช้พิมพ์ได้ทั้งต้นทุนรวมหรือเฉลี่ย อีกค่าคำนวณตามจำนวน), CalcTotalCost (ค่าที่ระบบคำนวณเอง = โหมด **Auto**: trade = จาก lot, แก้จำนวนอย่างเดียว = ปรับตามสัดส่วน, ต่อจากค่า Auto ของแถวก่อนหน้า, import = เท่า TotalCost), ManualTotalCost (ค่าที่ผู้ใช้ปรับเอง = โหมด **Manual** จำไว้แม้สลับกลับ Auto), IsCostManual (true → TotalCost = ManualTotalCost และแสดงป้าย "ปรับเอง"; ค่า Manual ไหลต่อเป็นฐานของแถวถัดไป; ปุ่ม Auto/Manual ในหน้า Update สลับไป-กลับได้โดยไม่เสียค่าที่ปรับไว้; trade ใหม่รีเซ็ตเป็น Auto โดยคิดต่อจากต้นทุนที่ใช้จริง), Price, MarketValue (ฟิลด์บังคับเดียว), Note — `UNIQUE (AssetId, AsOfDate)` อัปเดตซ้ำวันเดียวกัน = UPSERT ทับ

**Tax lots — ไม่มีตารางแยก (derived จาก transactions):** ต้นทุน RMF/SSF/LTF แยกรายปีซื้อ (pattern จาก Excel: *"2017/2023 Cost: 30,500 Avg: 10.9618"*) ได้จาก `GROUP BY ปีของ Buy txn` ต่อ asset ผ่าน view `v_tax_lots` — ตอน import จาก Excel ให้ backfill ประวัติเป็น Buy transaction รายปี (`meta: {"approximate": true}` เพราะไม่รู้วันซื้อจริง) ส่วนปีครบกำหนดคำนวณใน .NET ตามกฎแต่ละประเภท (LTF = ปีซื้อ + 7 ปีปฏิทิน, SSF = วันซื้อ + 10 ปีเต็ม, RMF = อายุ 55 + ถือครบ 5 ปี ซึ่งต้องเพิ่มฟิลด์วันเกิดใน users)

> **Decision (2026-11, FinNuxtV2):** lot = แถว `Buy` ใน transactions (ไม่มีตารางใหม่). แถว `Sell` เก็บการตัด lot ใน `meta.allocations` = `[{lotTxnId, quantity, unitCost}]` (FIFO อัตโนมัติ หรือผู้ใช้เลือก lot เอง; `lotTxnId = null` = ยอดยกมาก่อนมี Buy). ต้นทุนรวม (TotalCost) ใน position คำนวณจาก lot ที่เหลือ, `RealizedGain` เก็บในแถว Sell. Logic อยู่ที่ `Application/Common/LotMath.cs`; ดู lot ได้ที่ `GET /api/assets/{id}/lots`. ลบ Buy ที่ถูกตัดแล้วไม่ได้จนกว่าจะลบ Sell.

> **Decision (2026-12, FinNuxtV2) — ตัด/เพิ่มเงินสดอัตโนมัติ:** Buy/Sell (และใบซื้อออมทอง) เลือกบัญชีเงินสด/เงินฝาก (`PortCash`/`Deposit`/`CashOnHand`) ได้ — ระบบเขียน txn คู่ `Withdraw` (ซื้อ = qty×price+fee / ยอดจ่ายจริง) หรือ `Deposit` (ขาย = qty×price−fee) บนบัญชีนั้นใน `TransferGroupId` เดียวกับ Buy/Sell แล้วปรับ `MarketValue` ของ position วันนั้น. ยอดติดลบ = บันทึกได้แต่เตือน. ลบ Buy/Sell หรือขาเงินสดอย่างใดอย่างหนึ่ง = ลบทั้งคู่และคืนยอดวันนั้น (position วันหลังไม่ recalculate — กฎเดียวกับด้านบน). ถ้าไม่เลือกบัญชี พฤติกรรมเดิม (ผู้ใช้ Adjust เงินเอง).

**`price_series` / `price_history`** — instrument master + ราคาปิดย้อนหลัง (shared reference data — ดู §3.7) และ **`backtest_scenarios`** — config ของ backtest ที่ผู้ใช้บันทึกไว้ (user-scoped, ดู F7)

**Views:** `v_current_positions` (สถานะปัจจุบัน + stale indicator จาก AsOfDate), `v_portfolio_timeline` (Net Worth carry-forward), `v_cumulative_contributions` (เงินเข้า-ออกสะสม — แยก "พอร์ตโตเพราะเติมเงิน vs ราคาขึ้น"), `v_tax_lots` (ต้นทุนกองทุนลดหย่อนภาษีรายปีซื้อ), `v_asset_own_prices` (ราคาที่ผู้ใช้เคยกรอกใน positions ต่อ asset — fallback price series สำหรับ backtest ดู §3.7)

### 3.3 Flow: Transaction → Position

- **Phase 1 (Adjust-first):** ผู้ใช้แก้ตัวเลข asset ตรงๆ ผ่าน UI (จำนวน/ต้นทุน/ราคา/มูลค่า) → ระบบเขียน transaction type `Adjust` **1 แถวต่อการบันทึกครั้งนั้น** โดยเก็บ**ทุก**ฟิลด์ที่เปลี่ยนไว้ใน `Meta.changes` (เช่น แก้ Quantity กับ Price พร้อมกัน = 1 txn ไม่ใช่ 2), `Amount` = MarketValue ใหม่หลังปรับ แล้ว UPSERT position ของวันนั้น — ได้ audit trail ตั้งแต่วันแรกโดยผู้ใช้ไม่ต้องรู้จักคำว่า transaction
- **Phase ถัดไป (Transaction-driven):** กรอก Buy/Sell → ระบบคำนวณ Quantity/TotalCost ใหม่ (fee รวมเข้าต้นทุน), คำนวณ RealizedGain ตอนขาย, แล้วบันทึกเป็น position ของวันนั้นเช่นเดิม — ข้อมูล Adjust เก่าอยู่ร่วมตารางเดียวกัน ไม่ต้อง migrate
- ทั้งสอง path ต้องจบใน DB transaction เดียวกัน (insert txn + upsert position เป็น atomic)
- Dividend/Interest ที่บันทึกจริง ใช้เทียบกับ Projected Yield ว่า passive income เข้าตามคาดไหม

**Partial Adjust — carry-forward rule:** ผู้ใช้ไม่จำเป็นต้องกรอกครบทุกฟิลด์ต่อครั้ง (เช่น แก้แค่ Price อย่างเดียว) แต่ `positions` มี 4 ฟิลด์ที่สัมพันธ์กัน (`Quantity`, `TotalCost`, `Price`, `MarketValue`) ดังนั้นก่อน UPSERT ระบบต้อง**ดึงฟิลด์ที่ไม่ได้แก้จาก position ล่าสุดของ asset นั้นมา carry-forward ก่อนคำนวณ `MarketValue` ใหม่** — ห้าม insert ฟิลด์ที่ผู้ใช้ไม่ได้แก้เป็น NULL

**External cash flow tagging (จำเป็นสำหรับ F7 — ตัดสินใจ 2026-09-17, แก้ไข 2026-09-17 รอบ 2a):** Adjust เพียงอย่างเดียวบอกไม่ได้ว่ามูลค่าที่เปลี่ยนไปเป็น "ผลตอบแทน" หรือ "เงินใหม่ที่เติมเข้ามา/ถอนออก" (เช่น เงินฝาก 100,000 → 110,000 อาจเป็นดอกเบี้ยหรือโอนเงินเข้าก็ได้) แต่ TWR/XIRR ของพอร์ตจริง (F7a) และ counterfactual (F7c) ต้องรู้ external cash flow รายเดือน ดังนั้นหน้า Update Entry มีช่อง optional **"เงินเข้า/ออก (external)"** ต่อแถว — ถ้ากรอก ระบบเขียน txn `Deposit` (บวก) หรือ `Withdraw` (ลบ) เพิ่มอีก 1 แถวคู่กับ `Adjust` ของการบันทึกนั้น ใน DB transaction เดียวกัน (`Amount` ของ Deposit/Withdraw = เงินที่เข้า/ออกจริง, ไม่แตะ position เพิ่ม เพราะ Adjust สะท้อนมูลค่าใหม่อยู่แล้ว) — จับคู่กันด้วย `(AssetId, TxnDate)` เดียวกัน **ไม่ใช่ `TransferGroupId`** เพราะ `TransferGroupId` สงวนไว้สำหรับเหตุการณ์สองด้านแท้ๆ (ปันผลของ F6 = `Dividend` + `Deposit`, โอนเงินระหว่างพอร์ต) ซึ่งเป็น**ผลตอบแทนหรือการย้ายเงินภายใน ไม่ใช่เงินใหม่จากภายนอก** — ถ้า F7a นับทุก `Deposit` เป็น contribution จะนับปันผลของ F6 ซ้ำเป็นเงินใหม่ทันทีที่ F6 เปิดใช้งาน ดังนั้นนิยาม "เงินเข้า-ออกจากภายนอก" ของ F7 คือ `Type IN (Deposit, Withdraw) AND TransferGroupId IS NULL` เท่านั้น (query ตรงจาก `transactions`, ไม่ใช่ผ่าน `v_cumulative_contributions` ซึ่งยังนับทุก `Deposit` รวมกันแบบเดิม — caveat เรื่อง Buy+Deposit และ F6-Deposit นับซ้ำใน view นั้นยังเป็น future decision ที่ยังไม่แก้ เพราะ F6 ยังไม่มีอยู่จริง) — ไม่กรอกช่องนี้ (ส่ง `null`) = **ไม่แตะรายการที่เคย tag ไว้ของวันนั้น** (ไม่ใช่ "ลบทิ้ง" — เพราะ cash flow ไม่ใช่ฟิลด์ carry-forward แบบ Quantity/Price ที่ค่า `null` แปลว่า "ไม่เปลี่ยน" ได้อย่างปลอดภัย แต่เป็นเหตุการณ์ครั้งเดียว ถ้าตีความ `null` เป็น "ลบ" การกด บันทึกทั้งหมด ซ้ำของวันเดิมโดยไม่พิมพ์ช่องนี้ใหม่จะลบเงินที่เพิ่ง tag ไปโดยไม่ตั้งใจ) ต้องการลบรายการที่ tag ผิดให้ลบผ่าน `DELETE /api/transactions/{id}` ที่หน้า History โดยตรง ข้อมูลที่ import จาก Excel หรือบันทึกก่อนมีช่องนี้ถือว่า contribution "ไม่ทราบ" F7a/F7c ต้องแสดง banner "ข้อมูลเงินเข้า-ออกไม่ครบก่อนวันที่ X"

**ข้อจำกัด: การแก้ไขย้อนหลังไม่ cascade** เพราะ position แต่ละวันเป็นค่าที่ "บันทึกลง" ตรงๆ ไม่ได้ derive จาก replay transaction ทั้งหมดของ asset นั้นใหม่ทุกครั้ง การแก้ไข/ลบ Adjust หรือ Buy/Sell ของวันที่ย้อนหลัง**ไม่ทำให้ position ของวันหลังจากนั้น recalculate อัตโนมัติ** — สำหรับ Adjust-first ผลกระทบต่ำ (แต่ละวันเป็นค่าที่กรอกอิสระ) แต่สำหรับ Transaction-driven ที่ต้อง carry TotalCost ต่อกัน การแก้ Buy ย้อนหลังจะทำให้ position วันหลังๆ ผิดแบบไม่มีสัญญาณเตือน → UI ต้องเตือนผู้ใช้ทุกครั้งที่แก้ไข/ลบ transaction ที่ไม่ใช่ของวันล่าสุด ("การแก้ไขนี้จะไม่กระทบ position ที่บันทึกไปแล้วหลังจากวันนี้ กรุณารีวิวเอง")

**หมายเหตุ: `transactions` ไม่ใช่ append-only แบบเข้มงวด** — `PATCH`/`DELETE /api/transactions/{id}` (§6) แก้/ลบแถวเดิมตรงๆ (bump `UpdatedAt`) ไม่ได้สร้าง compensating entry ใหม่ ดังนั้น audit trail ที่ได้คือ "รู้ว่าแถวไหนเคยถูกแก้" ไม่ใช่ "เห็นค่าทุกเวอร์ชันที่เคยแก้" — ถ้าต้องการ full edit history ในอนาคตต้องเพิ่ม audit table แยก

### 3.4 ระดับความละเอียดยืดหยุ่นได้ต่อ asset

ไม่ต้องมีโหมดพิเศษ — ความละเอียดขึ้นกับว่าสร้าง asset ยังไง:
- ติดตามพอร์ตหุ้นเป็นก้อนเดียว → asset เดียวชื่อ "Port Book-A" (unit THB, กรอกมูลค่ารวม)
- อยากแตกรายหุ้น → สร้าง asset ต่อหุ้น (PTT, AOT, ...) + asset `PortCash` แล้วมูลค่าของ portfolio = Σ position ล่าสุดของทุก asset
- เริ่มแบบก้อนเดียวตอน import จาก Excel แล้วค่อยแตกทีหลังได้ (ปิด asset เดิม เปิด asset ใหม่ ประวัติเก่ายังอยู่)

### 3.5 กรณีพิเศษ: ออมทอง (Gold Saving)

Excel มี logic เฉพาะ: เงินสะสม (บาท) → น้ำหนักทองสะสม (กรัม) → ต้นทุนเฉลี่ย/หน่วย → เทียบราคาตลาดวันนี้

โมเดลด้วย `assets` ปกติได้: Unit = `Gram`, position ล่าสุดมี Quantity = 213.5498, TotalCost = ต้นทุนรวม (บาท), Price = ราคาทองตลาด แต่หน้าจอ UI ต้องมี **Gold Widget เฉพาะ** ที่แสดง: เงินสะสมรวม, น้ำหนักรวม, ราคาเฉลี่ย vs ราคาตลาด, กำไรส่วนต่าง (ทั้ง บาท และ %)

### 3.6 Performance note (ไม่ต้องทำตอนนี้)

`v_portfolio_timeline` คำนวณผ่าน LATERAL join ต่อคู่ (event_date × asset) ทุกคู่ — หลัง import ประวัติหลายปีแบบรายเดือน/รายวันของหลาย asset จำนวนแถวที่ query จะโตเป็น N_dates × N_assets ถ้ารู้สึกช้าตอนโหลดกราฟ Net Worth ให้พิจารณา materialize เป็น table + refresh (cron หรือ trigger) แทน — ยังไม่ต้องทำใน Phase 1 เพราะขนาดข้อมูลระดับ personal use

### 3.7 Price history & instruments (รองรับ Phase 2 auto-price และ F7 Backtest)

> เพิ่ม 2026-09-17 (schema v8) — รายละเอียดการค้นคว้าแหล่งข้อมูล/methodology อยู่ใน `doc/backtest-research.md`

**ปัญหา:** ราคาเดียวที่ระบบมีคือ `positions.price` ซึ่งเป็นค่าที่ผู้ใช้กรอกมือ เฉพาะ asset ที่ถือ เฉพาะวันที่จด — backtest สินทรัพย์ที่ไม่เคยถือ, benchmark (SET TRI, ทอง, BTC) หรือช่วงเวลาที่ไม่ได้จดทำไม่ได้เลย และ Phase 2 (auto price) ก็ต้องการที่เก็บราคาย้อนหลังแบบเดียวกันอยู่แล้ว

**โมเดล (2 ตาราง + 1 คอลัมน์ + 1 view):**

- **`price_series`** — instrument master 1 แถวต่อ series: `Symbol` (canonical เช่น `YAHOO:PTT.BK`, `YAHOO:^SET.BK`, `SECFUND:<proj_id>`, `BITKUB:BTC_THB`, `GOLD:BAR965_SELL`, `RATE:DEPOSIT_1Y`, `CSV:SET_TRI`), `Name`, `Kind` (`Stock` / `Index` / `Fund` / `Crypto` / `Gold` / `Rate` / `Other`), `Currency` (THB default), `Source` (`Csv` / `Yahoo` / `SecFund` / `Bitkub` / `GoldTraders` / `Rate` / `OwnPositions`), **`IsTotalReturn`** (รวมปันผล reinvest หรือไม่ — สำคัญมากต่อความถูกต้องของ backtest ระยะยาว), `FetchConfig` (JSONB — parameter เฉพาะ source เช่น symbol ของ Yahoo, `proj_id` ของ SEC), `LastFetchedAt`, **`OwnerUserId` (nullable)**
- **`price_history`** — `(SeriesId, PriceDate)` → `Close` (numeric(18,6)) + `Source` ต่อแถว (provenance: มาจาก API หรือ CSV) — เก็บแค่ close ไม่เก็บ OHLC เพราะ engine ทำงานบน monthly bar (§F7) สำหรับ `Kind = Rate` ค่า `Close` คือ % ต่อปี (engine ทบต้นรายเดือนให้)
- **`assets.PriceSeriesId` (nullable FK)** — ผูก asset ที่ถืออยู่กับ series ที่เป็นราคาตลาดของมัน (Phase 2 ใช้อัปเดตราคาอัตโนมัติ, F7 ใช้เป็นราคาย้อนหลังของขานั้น)
- **`v_asset_own_prices`** — `positions.price` ต่อ asset ต่อวันที่ (เฉพาะแถวที่มี price) เป็น fallback series จากข้อมูลที่ผู้ใช้กรอกเอง

**Tenancy — ข้อยกเว้นของกฎ user-scoped:** `price_series` / `price_history` เป็น **shared reference data** ตารางแรกของระบบ (ราคา SET วันเดียวกันเหมือนกันทุก user ไม่มีเหตุผลต้อง fetch/เก็บซ้ำต่อคน) กติกาคือ `OwnerUserId IS NULL` = global (สร้างโดย fetcher/ระบบ) ส่วน series ที่ผู้ใช้ upload CSV เองมี `OwnerUserId` = ผู้ใช้นั้น → EF Core query filter ของ `PriceSeries` คือ `OwnerUserId == null || OwnerUserId == currentUser` (ยังต้องนิยามใน `AppDbContext.OnModelCreating` ตามกฎเดิม) ส่วน `price_history` ไม่มี `UserId` — เข้าถึงผ่าน series เท่านั้น `backtest_scenarios` เป็น user-scoped ปกติ (มี `UserId` + filter เหมือน 5 ตารางเดิม)

**การหาราคาให้แต่ละขาของ backtest (resolution order):** (1) ผู้ใช้ระบุ `SeriesId` ตรงๆ → (2) ถ้าเลือก asset ที่ถืออยู่ ใช้ `asset.PriceSeriesId` → (3) ถ้าไม่มี ใช้ `v_asset_own_prices` ของ asset นั้น (พร้อม warning ว่าเป็นข้อมูล sparse ที่กรอกเอง) → (4) ไม่มีเลย = error พร้อม coverage report ว่าขาไหนขาดข้อมูลช่วงไหน

**แหล่งข้อมูล (สรุป — รายละเอียดใน `doc/backtest-research.md`):** รอบแรก = CSV import (preview + mapping เหมือน Excel wizard ของ F1, รองรับปี พ.ศ./comma/`D/M/YYYY`) + `v_asset_own_prices` + fetcher **Yahoo Finance `.BK`** (หุ้น/ดัชนี SET, price-only) ต่อมา = SEC Open API (NAV กองทุน, key ฟรี), Bitkub public API (crypto), สมาคมค้าทองคำ (scrape HTML — เปราะบาง มี CSV fallback) ทุก fetcher implement interface เดียว `IPriceSource.FetchAsync(series, from, to)` ใน Infrastructure และมี `BackgroundService` refresh รายวันใน Phase 2c

---

## 4. Core Features — Phase 1 (Manual Entry)

### F1: Portfolio Setup (ครั้งเดียว)
- CRUD Portfolio → Asset ด้วย `UForm`, `USelect`, `UTable`
- Import Wizard จาก Excel เดิม (อัปโหลด CSV/XLSX → map columns → สร้าง master data + ย้อนประวัติ position ทั้งหมดเข้า DB) — **สำคัญมาก** เพราะข้อมูลย้อนหลังหลายปีคือ asset ที่มีค่าที่สุดของระบบนี้

**แนวทาง import (ตัดสินแล้ว — import ประวัติทั้งหมด ไม่ใช่แค่ยอดรวม/ค่าล่าสุด ดู Open Question #1):**
1. Preview step (`POST /api/import/excel/preview`) — แสดง column mapping ที่ตรวจจับได้ให้ผู้ใช้ยืนยัน/แก้ก่อน commit จริง แยกจาก endpoint commit (`POST /api/import/excel`)
2. สร้าง `Portfolio` + `Asset` master data จากหัวคอลัมน์ก่อน 1 รอบ — ต้องมี asset-mapping step สำหรับบัญชี/สินทรัพย์ที่เคยปิดหรือเปลี่ยนชื่อระหว่างทาง (เช่น IFEC/ITD) ไม่ให้สร้างซ้ำ
3. ต่อ 1 snapshot รายเดือนต่อ asset → เขียน `Adjust` txn (`meta: {"changes": {...ฟิลด์ที่ import}, "source": "excel_import", "approximate": true}`) + UPSERT `positions` ของวันนั้น
4. RMF/SSF/LTF cost basis รายปี → backfill เป็น `Buy` txn รายปี **เรียงตามลำดับเวลาเก่า→ใหม่เท่านั้น** (จำเป็นเพราะ `TotalCost` ถูกคำนวณสะสมทีละ step ถ้า import สลับลำดับปี ต้นทุนเฉลี่ยจะผิด)
5. ใช้ date-normalization convention เดียวกันทั้งระบบ: เก็บวันที่ที่จดไว้จริงจาก Excel ตรงๆ ไม่ปัดเป็นสิ้นเดือน (Excel เดิมจด "~28 ของเดือน" ไม่ตรงกันทุกเดือน)
6. UPSERT บน `(asset_id, as_of_date)` ทำให้ import script รันซ้ำได้โดยไม่ซ้ำข้อมูล (idempotent)

### F2: Update Entry — บันทึก Position แบบ Event-driven (หน้าจอที่สำคัญที่สุด)

การบันทึกไม่ผูกรอบเดือน — บันทึกเมื่อมีเหตุ: ซื้อหุ้นเพิ่ม, เงินฝากเข้า, ราคาขยับแรง, หรืออยากรีวิวพอร์ต (รอบเดือนใน Excel เดิมเป็นแค่ข้อจำกัดของการทำมือ)

- **อัปเดตเฉพาะที่เปลี่ยน:** เลือก asset ที่ต้องการ กรอกค่าใหม่ → เกิด transaction (Adjust) + position ลงวันที่นั้น asset อื่นไม่ต้องแตะ (ระบบ carry-forward ค่าล่าสุดให้)
- หน้า overview เป็น list จัดกลุ่มตาม portfolio แสดง "1 row ต่อ asset" (จาก `v_current_positions`) พร้อมค่าล่าสุด + วันที่อัปเดตล่าสุด — แก้เลขในแถวได้เลย
- แสดง Δ จาก position ก่อนหน้าแบบ real-time ต่อแถว (เขียว/แดง)
- **Full Review mode (optional):** ปุ่ม "รีวิวทั้งพอร์ต" ไล่ทุกบัญชีเหมือนที่เคยทำรายเดือนใน Excel — สำหรับคนที่ยังอยากมี checkpoint ครบทุกบัญชีเป็นระยะ ระบบไฮไลต์ asset ที่ไม่ได้อัปเดตนานให้ด้วย (stale indicator เช่น "อัปเดตล่าสุด 4 เดือนก่อน" จาก AsOfDate)
- **ช่อง "เงินเข้า/ออก (external)" ต่อแถว (optional — เพิ่ม 2026-09-17 เพื่อรองรับ F7):** กรอกเมื่อการเปลี่ยนแปลงครั้งนั้นมีเงินใหม่เข้า/ถอนออกจริง (ไม่ใช่ราคาขึ้นลง) ระบบเขียน `Deposit`/`Withdraw` txn คู่กับ `Adjust` ใน `TransferGroupId` เดียวกัน (ดู §3.3 "External cash flow tagging") — grid ยังเรียบง่ายเหมือนเดิม ช่องนี้ว่างได้ตลอดถ้าไม่มีเงินใหม่

### F3: Dashboard
- **Metric Cards:** Net Worth, เปลี่ยนแปลงเดือนนี้ (บาท / %), Total Unrealized Gain/Loss, Projected Annual Passive Income
- **Allocation Pie Chart:** สัดส่วนตาม AccountCategory (ตรงกับ pie ใน Excel: บัญชีหุ้น, ออมทอง, เงินฝาก, กองทุนรวม, LTF/SSF, RMF, กองทุน AI, Crypto, เงินสด, ตราสารตลาดเงิน)
- **Net Worth Line Chart:** เส้นมูลค่าพอร์ตจาก `v_portfolio_timeline` — จุดกราฟคือทุกวันที่มี event ไม่ใช่รอบเดือน (เลือก resample เป็นรายเดือนได้ตอนดูช่วงยาว)
- **Top Movers:** position ที่ +/- มากสุดในเดือนนั้น

### F4: Manual Price Update
- หน้าจอ update ราคาตลาดเร็วๆ สำหรับสินทรัพย์ที่มีราคาตลาด (หุ้น, กองทุน, ทอง, crypto) → ระบบบันทึกเป็น position ของวันนั้นให้ (ผ่าน Adjust txn เช่นกัน)

### F5: Maturity & Tax Planner (จาก pain point ใน Excel)
- ปฏิทินแสดง: หุ้นกู้/สลาก/LTF/SSF/RMF ที่จะครบกำหนด (จาก Asset.MaturityDate และ `v_tax_lots` + กฎครบกำหนดต่อประเภท)
- แจ้งเตือนใน Dashboard เมื่อใกล้ครบกำหนด (เช่น note "Mature 2025/2568" ใน Excel จะกลายเป็น badge อัตโนมัติ)

---

### F6: Dividend Generator — key ประกาศ XD แล้วให้ระบบ generate เงินเข้า
- ผู้ใช้ key ประกาศปันผล: asset, วัน XD, วันจ่าย, ปันผล/หน่วย, % หักภาษี ณ ที่จ่าย, บัญชีเงินสดปลายทาง
- ระบบคำนวณจากข้อมูลที่มีอยู่แล้ว: **หน่วยที่ถือ ณ วัน XD = position ล่าสุด ≤ XdDate** (carry-forward) → gross = หน่วย × ปันผล/หน่วย → net = gross × (1 − tax%)
- ถึงวันจ่าย → generate คู่ transaction ใน `TransferGroupId` เดียวกัน: `Dividend` บน asset ต้นทาง (บันทึกรายได้ ไว้เทียบ Projected Yield — ไม่แตะ position) + `Deposit` เข้าบัญชีเงินสดปลายทาง (upsert position ของบัญชีนั้น) โดยเก็บ gross/tax/dps/units ไว้ใน Meta เพื่อ audit
- แสดงรายการ Pending ให้กด Confirm ก่อน generate (กันกรณีขายก่อน XD แล้วลืมอัปเดต)
- Dashboard ได้ metric ใหม่ฟรี: **Actual Passive Income (YTD)** จาก Σ Dividend/Interest txn เทียบกับ Projected

### F7: Backtest & Performance (Phase 2 — F7a implement แล้ว 2026-09-17, F7b/F7c ยังเป็น design)

> พื้นฐานข้อมูล: §3.7 (price history) + §3.3 (external cash flow tagging) — research และ methodology เต็มใน `doc/backtest-research.md`

**F7a — Actual Performance Analytics (พอร์ตจริง):** จาก `v_portfolio_timeline` (มูลค่า) + txn `Deposit`/`Withdraw` (external flow) → resample รายเดือน → **TWR (CAGR)** และ **XIRR** ควบคู่เสมอ, volatility, Sharpe/Sortino (risk-free จาก rate series), max drawdown (peak/trough/ฟื้นเมื่อไหร่), Calmar, ตารางผลตอบแทนรายปี, เส้น "มูลค่าพอร์ต vs เงินลงทุนสะสม" ไม่ต้องมีราคาย้อนหลังใหม่ — เป็น milestone แรกและเป็น baseline ให้ F7b/F7c เทียบ ถ้าช่วงใดไม่มีข้อมูล cash flow (ก่อนเริ่ม tag / import จาก Excel) แสดง banner "เงินเข้า-ออกไม่ครบก่อนวันที่ X" และคำนวณเฉพาะช่วงที่เชื่อถือได้

**F7b — Strategy / Allocation Backtest:** ผู้ใช้กำหนด: ขา allocation (เลือก `price_series` หรือ asset ที่ถือ + น้ำหนัก %), เงินตั้งต้น, DCA รายเดือน, กฎ rebalance (`None` / `Monthly` / `Quarterly` / `Yearly` / `Threshold N%`), ค่าธรรมเนียม % ต่อรายการ + expense ratio ต่อปีต่อขา (optional), benchmark series, ช่วงวันที่ → engine จำลองบน **monthly bar** (close สิ้นเดือน, forward-fill เดือนที่ขาด, contribution + rebalance ทำที่ close ของ bar เดียวกัน ไม่มี look-ahead, เศษหน่วยได้) → ผลลัพธ์: equity curve vs benchmark vs เงินลงทุนสะสม, drawdown chart, metrics table (ชุดเดียวกับ F7a), calendar-year bar chart, allocation สุดท้าย, `warnings[]` (ขาที่เป็น price-only, ช่วงที่ถูกตัดเพราะข้อมูลไม่ครบ, เดือนที่ forward-fill)

**F7c — Counterfactual on own history:** เหมือน F7b แต่ contribution source = "ประวัติของฉัน": เงินเข้า/ออกรายเดือนดึงจากผลต่างของ `v_cumulative_contributions` แทนตัวเลข fixed แล้ววาดทับเส้นพอร์ตจริง (F7a) — ตอบคำถาม "ถ้าเอาเงินก้อนเดิมที่ใส่จริง ไปลง allocation แบบอื่น จะต่างกันเท่าไหร่" ข้อจำกัด: ช่วงที่ contribution ไม่ครบ (banner เดียวกับ F7a) จะถูกตัดออกจากช่วง backtest

**Saved scenarios:** บันทึก config ของ F7b/F7c เป็นชื่อใน `backtest_scenarios` (user-scoped, เก็บแค่ config JSONB — ผลลัพธ์ไม่ persist คำนวณใหม่ทุกครั้งเพราะราคาย้อนหลังอาจถูกเติม/แก้) เปิดเทียบหลาย scenario บนกราฟเดียวได้

**Engine (ตัดสินใจแล้ว):** เขียนเองใน `Application/Common/Finance/` (`MonthlyResampler`, `ReturnMetrics`, `BacktestEngine` เป็น pure function รับ request + dictionary ของ series → result) **มูลค่าเงินทุกจุด (cash flow, มูลค่าพอร์ต, drawdown เป็นบาท) เป็น `decimal` ตลอดสาย ไม่แปลงเป็น `double` เด็ดขาด** — แต่ขั้นตอนหา "อัตรา" (rate/ratio ที่ไม่มีหน่วยเงิน เช่น root-finding ของ XIRR, การยกกำลังเศษส่วนของ CAGR, sqrt ของ volatility) **อนุญาตให้ใช้ `double` ภายในได้** เพราะ .NET ไม่มี `Math.Pow`/`Math.Sqrt` เวอร์ชัน `decimal` และเขียนเอง (Newton บน `decimal`) มีความเสี่ยง/ต้นทุนสูงกว่าประโยชน์ที่ได้ — ค่าที่ใส่เข้า (cash flow แต่ละก้อน) และค่าที่ได้ออกมาสุดท้ายยังเป็น `decimal` ทั้งคู่ มีแค่ขั้นตอนคำนวณตรงกลางของ "อัตรา" เท่านั้นที่แวะ `double` ไม่ใช่ library ภายนอก เพราะ library ฝั่ง .NET ที่มีเป็น trade-signal engine ที่ใช้ `double` ทั้งระบบ ไม่ตรงกับ allocation backtest บน monthly bar (เหตุผลเต็มใน `doc/backtest-research.md` §3)

**UI:** หน้าใหม่ `/backtest` (เพิ่มลิงก์ใน sidebar): ฟอร์ม config ด้านซ้าย/บน, ผลลัพธ์เป็น equity curve (reuse pattern `NetWorthLineChart.vue` แบบหลาย series), drawdown chart, metrics table, calendar-year bar chart, list scenario ที่บันทึกไว้ — F7a แสดงบน Dashboard เป็น card "ผลตอบแทน (TWR / XIRR)" + ลิงก์ไปหน้า `/backtest` เพื่อดูละเอียด หน้าจัดการ `price_series` (list / สร้าง / upload CSV / กด fetch / ดูกราฟ) อยู่ใต้ Price Update (F4) เพราะเป็นเรื่องราคาเหมือนกัน

## 5. Financial Calculations (Backend .NET)

ทุกการคำนวณเงินใช้ `decimal` เท่านั้น (ห้าม `double`)

| Metric | สูตร |
|---|---|
| Asset Market Value | `Quantity × Price` (หรือกรอกมูลค่ารวมตรงๆ สำหรับ Deposit/Cash) |
| Net Worth | Σ position ล่าสุดของทุก asset ที่ IsActive (carry-forward) |
| Unrealized G/L | `MarketValue − TotalCost` และ % |
| Change | `Position(t) − Position(t−1)` — เทียบกับ position ก่อนหน้า ไม่ว่าห่างกันกี่วัน |
| เปลี่ยนแปลงเดือนนี้ (Metric Card) | Net Worth ล่าสุด (จาก `v_current_positions`) `−` Net Worth แบบ carry-forward ณ **วันสุดท้ายของเดือนก่อนหน้า** (จาก `v_portfolio_timeline`) — pin จุดอ้างอิงนี้ตายตัว ไม่ตีความ "เดือนนี้" แบบอื่น เพราะข้อมูลเป็น sparse + carry-forward |
| Projected Passive Income | Σ `MarketValue × YieldRatePct` |
| Actual Passive Income | Σ `Dividend` + `Interest` txn ในช่วงเวลา (net หลังหักภาษี) |
| Liquidity Ratio | (Deposit + CashOnHand + ตราสารตลาดเงิน) ÷ Net Worth |
| Allocation % | มูลค่าต่อ Category ÷ Net Worth |
| Gold Avg Cost | เงินสะสมรวม ÷ น้ำหนักรวม (คำนวณใหม่ทุกครั้งที่ซื้อเพิ่ม) |

**สูตรสำหรับ F7 (Backtest & Performance) — คำนวณบน monthly bar, `decimal` ล้วน:**

| Metric | สูตร |
|---|---|
| Monthly return (TWR) | `r_t = (V_t − C_t) / V_{t−1} − 1` โดย `C_t` = external cash flow สุทธิของเดือน t (Deposit − Withdraw) — ตัดผลของ "เงินใหม่" ออกก่อน |
| CAGR (time-weighted) | `(Π(1 + r_t))^(12 / n_months) − 1` — วัดฝีมือ strategy ไม่ขึ้นกับจังหวะเติมเงิน |
| XIRR (money-weighted) | `r` ที่ทำให้ `Σ CF_i / (1 + r)^(d_i / 365) = 0` (มูลค่าปลายทางเป็น CF สุดท้าย) — cash flow ที่ใส่เข้า/มูลค่าที่ได้เป็น `decimal`, root-finding ภายในใช้ `double` ได้ (เป็นอัตรา ไม่ใช่เงิน — ดูหมายเหตุ engine ด้านบน) |
| Volatility (annualised) | `σ(r_t) × √12` (sqrt ของอัตราผลตอบแทน ใช้ `double` ภายในได้เช่นกัน) |
| Sharpe / Sortino | `(CAGR − r_f) / σ_ann` — Sortino ใช้ σ เฉพาะเดือนติดลบ; `r_f` จาก rate series ที่เลือก |
| Max drawdown | `min_t (I_t / max_{s≤t} I_s − 1)` บน TWR index `I_t = Π(1 + r_s)` + วันที่ peak/trough/recovery |
| Calmar | `CAGR / |MDD|` |
| Calendar-year return | chain-link `r_t` ภายในปีนั้น |

> ทั้ง CAGR และ XIRR แสดงคู่กันเสมอ — สถิติความเสี่ยงทั้งหมดใช้ TWR series เท่านั้น (ปีที่เติมเงินเยอะต้องไม่ปลอมเป็นปีที่ผลตอบแทนดี)

---

## 6. API Design (สรุปย่อ)

```
POST   /api/auth/register | /login | /refresh
GET    /api/portfolios                          (+ nested assets จาก v_current_positions)
POST   /api/portfolios | /assets
PATCH  /api/assets/{id}/adjust?date=            (Adjust → txn 'Adjust' + upsert position)
POST   /api/transactions                        (Buy/Sell/Dividend/... → upsert position)
PATCH  /api/transactions/{id}                   (แก้รายการที่กรอกผิด — ไม่ recalculate position ย้อนหลังอัตโนมัติ ดู 3.3)
DELETE /api/transactions/{id}                   (ลบรายการที่กรอกผิด — เงื่อนไขเดียวกับ PATCH)
GET    /api/assets/{id}/transactions            (ประวัติรายการ)
GET    /api/assets/{id}/positions               (มูลค่าย้อนหลังของ asset)
GET    /api/portfolio/stale?olderThanDays=90    → asset ที่ไม่ได้อัปเดตนาน
GET    /api/dashboard/summary
GET    /api/dashboard/networth-history?from=&to=
GET    /api/dashboard/allocation?date=
GET    /api/planner/maturities
GET    /api/dividend-events?status=Pending      (ดู F6 — list ประกาศปันผล/ดอกเบี้ย)
POST   /api/dividend-events                     (key ประกาศ XD/วันจ่าย/ปันผลต่อหน่วย/ภาษี/บัญชีปลายทาง)
POST   /api/dividend-events/{id}/generate       (confirm → generate คู่ txn Dividend+Deposit, ดู F6)
POST   /api/import/excel/preview                (multipart upload → column mapping แบบ dry-run ไม่ commit)
POST   /api/import/excel                        (multipart upload → commit จริง ดู F1)

--- Phase 2 (F7 + price data — ดู §3.7, F7) ---
GET    /api/dashboard/performance?from=&to=     (F7a — TWR/XIRR/MDD ของพอร์ตจริง + warnings ช่วงที่ cash flow ไม่ครบ)
POST   /api/backtest/run                        (F7b/F7c — stateless: body = config, คืน equity curve + metrics + warnings)
GET    /api/backtest/scenarios                  (list scenario ที่บันทึกไว้ของ user)
POST   /api/backtest/scenarios                  (บันทึก config เป็นชื่อ)
PATCH  /api/backtest/scenarios/{id}             (แก้ชื่อ/config)
DELETE /api/backtest/scenarios/{id}
GET    /api/price-series                        (list instrument ที่มองเห็น: global + ของตัวเอง)
POST   /api/price-series                        (สร้าง series ใหม่ — CSV/Rate/Yahoo ฯลฯ)
POST   /api/price-series/{id}/import-csv        (multipart → preview/mapping → upsert on (series, date))
POST   /api/price-series/{id}/fetch?from=&to=   (ดึงจาก IPriceSource ตาม Source ของ series แล้ว upsert)
GET    /api/price-series/{id}/history?from=&to= (ราคาย้อนหลังของ series)
```

---

## 7. User System & Security

- **Phase 1:** Single-tenant per user — ทุก entity ผูก `UserId`, query ผ่าน global filter ใน EF Core กัน data leak ระหว่าง user ตั้งแต่ระดับ ORM
- **Auth ใช้ `PasswordHasher<T>` ของ ASP.NET Identity สำหรับ hash รหัสผ่านเท่านั้น** — ไม่ใช้ `IdentityDbContext`/`UserManager`/ตาราง `AspNetUsers` เต็มรูปแบบ เพราะตาราง `users` ใน schema ตั้งใจให้เรียบง่าย (ไม่มี NormalizedEmail/SecurityStamp/lockout fields ฯลฯ ที่ Identity เต็มรูปแบบต้องการ) + Phase 1 ยังไม่ต้องการ role/claims ของ Identity (ดู Future ด้านล่าง)
- JWT (Access 15 นาที) + **Refresh Token แบบ persist ลง DB** (`refresh_tokens` table, schema v6) — เก็บ hash ของ token ไม่เก็บ raw value (เหมือนหลักการเดียวกับ password_hash) เพื่อให้ revoke ได้และตรวจจับ token reuse ได้ตอน rotate
- ข้อมูลการเงินส่วนตัว → บังคับ HTTPS, ไม่ log request body ที่มีตัวเลขเงิน
- **Future:** เชิญสมาชิกครอบครัวดูพอร์ตแบบ read-only (Role: Owner / Viewer)

---

## 8. Roadmap

| Phase | Scope | Definition of Done |
|---|---|---|
| **0 — Simple Core rebuild** (เริ่ม 2026-10-19, vertical slice) | สร้างใหม่ใน `FinNuxtV2`: Auth, Portfolio/Asset, Update Entry + History, Dashboard, Excel Import ตาม §1.1 | ใช้ได้จริงบนเบราว์เซอร์ตั้งแต่ first-run → import → update → dashboard |
| **1 — Manual Core** | Auth, Master data CRUD, Excel Import, Update Entry (Adjust-first), Dashboard | เลิกใช้ Excel ได้ 100% พร้อมข้อมูลย้อนหลังครบ |
| **2 — Price Data + Backtest** (แก้ 2026-09-17) | **2a:** ตาราง `price_series`/`price_history` + `assets.PriceSeriesId` (schema v8), CSV import wizard สำหรับราคา, fetcher Yahoo `.BK`, external cash-flow tagging ใน Update Entry, **F7a** (performance ของพอร์ตจริง) **2b:** backtest engine (`decimal`, monthly bar) + **F7b/F7c** + หน้า `/backtest` + saved scenarios **2c:** fetcher SEC NAV / Bitkub / สมาคมค้าทองคำ + `BackgroundService` refresh รายวัน → ราคาปัจจุบันของ asset ที่ผูก series อัปเดตอัตโนมัติ (เป้าเดิมของ "Auto Price") | 2a: เห็น TWR/XIRR ของพอร์ตจริงบน Dashboard; 2b: รัน backtest allocation เทียบ SET TRI ได้; 2c: CurrentPrice อัปเดตรายวันโดยไม่ต้องกรอก |
| **3 — Insights** | LLM API วิเคราะห์ risk/allocation, แนะนำ rebalance (ใช้ผล F7b เป็นหลักฐาน), อธิบายผล backtest เป็นภาษาคน, สรุปพอร์ตรายเดือน | รายงาน AI รายเดือนอัตโนมัติ |

> **หมายเหตุ Phase 2:** แหล่งข้อมูลหลักยังเป็นแหล่งไทยโดยตรง (SEC API สำหรับ NAV กองทุน, สมาคมค้าทองคำ, Bitkub) เพราะ Yahoo ครอบคลุมกองทุนไทย/ทองไม่ดี — แต่ **Yahoo `.BK` ใช้เป็น fetcher ตัวแรก** สำหรับหุ้น/ดัชนี SET เพราะฟรี ไม่ต้อง key และครอบคลุมหุ้นไทยดี (เป็น price index ไม่รวมปันผล — SET TRI ให้ import ผ่าน CSV) รายละเอียดใน `doc/backtest-research.md` §2

---

## 9. Out of Scope (Phase 1)

- ~~ธุรกรรมรายรายการ~~ → ตาราง `transactions` มีตั้งแต่ Phase 1 (รองรับ Adjust) แต่ **UI กรอก Buy/Sell เต็มรูปแบบ + realized gain report** เป็น Phase 1.5
- Multi-currency conversion (บัญชี SCB-SG บันทึกมูลค่าเป็น THB ที่แปลงแล้วเหมือนใน Excel)
- Mobile app (ใช้ responsive web)

---

## 10. Open Questions

1. ~~Import จาก Excel: ย้อนประวัติ position รายเดือนทุก asset หรือเอาเฉพาะยอดรวม + ค่าล่าสุด?~~ → **ตัดสินแล้ว: import ประวัติทั้งหมด** เพราะ cost ต่ำ (แค่ insert row ต่อ snapshot) แต่ได้ Net Worth Timeline ย้อนหลังทันทีวันแรกที่เปิดระบบ — ดูแนวทางเต็มใน F1 (Section 4)
2. ~~บัญชีที่ปิดแล้ว (มูลค่า 0 เช่น IFEC/ITD ที่ note ว่า "ถอนไม่ได้") ต้องการแสดงเป็น archived หรือซ่อนถาวร?~~ → **ตัดสินแล้ว: archived ผ่าน `is_active = false`** (ไม่ลบทิ้ง) เพื่อให้ historical timeline ยังคำนวณ Net Worth ย้อนหลังถูกต้อง — UI มี tab/filter "Archived" แยกจากหน้า overview หลัก
3. ~~อัปเดตซ้ำวันเดียวกันทับหรือเก็บทุกครั้ง~~ → **ตัดสินแล้ว: ทับ row เดิม** — 1 position ต่อ asset ต่อวัน, การอัปเดตซ้ำในวันเดียวกันเป็น UPSERT (`INSERT ... ON CONFLICT (asset_id, as_of_date) DO UPDATE`)
4. ~~Backtest ใช้ library หรือเขียนเอง / bar รายวันหรือรายเดือน~~ → **ตัดสินแล้ว (2026-09-17): เขียนเอง `decimal` ล้วน, monthly bar, แสดง CAGR และ XIRR คู่กันเสมอ** — ดู F7 และ `doc/backtest-research.md`
5. ~~ราคาย้อนหลังเก็บต่อ user หรือ shared~~ → **ตัดสินแล้ว: shared reference data** (`price_series.OwnerUserId` NULL = global, non-NULL = CSV ส่วนตัว) — ดู §3.7
6. **(เปิดอยู่ — ตัดสินก่อน implement 2a)** ช่อง "เงินเข้า/ออก (external)" ใน Update Entry ควรเข้าใน Phase 1 เลย (เพื่อให้ข้อมูลตั้งแต่วันนี้ใช้กับ F7a ได้) หรือรอ Phase 2a — แนวโน้ม: ทำใน Phase 1 เพราะเป็น 1 ช่อง + 1 txn ไม่กระทบโครงสร้างอื่น
7. **(เปิดอยู่)** SET official data (SMART Marketplace / Settrade Open API — ต้องลงทะเบียน) คุ้มที่จะทำเป็น fetcher หรือใช้ Yahoo + CSV (SET TRI) ไปตลอด
8. **(เปิดอยู่)** F7c กับกอง RMF/SSF — counterfactual ควรจำลองสิทธิ์ลดหย่อนภาษีเป็น "ผลตอบแทน" ด้วยหรือไม่ (ทำให้เทียบ RMF กับกองปกติยุติธรรมขึ้น แต่ซับซ้อน) — default: ไม่จำลอง แสดง note แทน
