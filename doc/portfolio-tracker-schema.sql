-- ============================================================
-- Portfolio Tracker — PostgreSQL Schema (v8)
-- โมเดล: User → Portfolio → Asset → Transaction / Position (+ DividendEvent)
--
--   Transaction = ต้นทาง (event: Buy/Sell/Deposit/Adjust — correctable,
--                 ไม่ใช่ append-only เพราะ UI/API รองรับแก้ไข/ลบรายการที่
--                 กรอกผิด ดู comment ที่ตาราง transactions)
--   Position    = ผลสรุปที่ถูก "บันทึกลง" ณ วันที่สนใจ
--                 (สถานะปัจจุบัน = position row ล่าสุดของ asset)
--
-- เปลี่ยนจาก v3: ยุบ SecuritiesAccount/SubAccount เหลือ Portfolio,
-- ยุบ positions + position_snapshots เหลือตาราง positions เดียว,
-- ตัด Summary/Detailed mode (เงินฝาก = portfolio ที่มี asset เดียว),
-- ตัดตาราง tax_lots (derived จาก Buy transactions แทน)
--
-- เปลี่ยนจาก v4 (design review ก่อน scaffold):
--   1. เพิ่ม user_id ตรงๆ (denormalized) บน assets/transactions/positions/
--      dividend_events เพื่อให้ EF Core global query filter (ดู PRD §7)
--      ผูก UserId ได้ทุกตารางโดยไม่ต้อง join ผ่าน portfolio ทุกครั้ง
--   2. v_portfolio_timeline: เอา is_active filter ออกจาก query หลัก —
--      เดิม filter ทำให้ archive asset ⇒ Net Worth ย้อนหลังหายไปด้วย
--      ขัดกับเจตนาการ archive ใน Open Question #2
--   3. v_cumulative_contributions: เพิ่ม GROUP BY กัน row ซ้ำต่อวัน
--   4. ยกเลิกป้าย "append-only" ของ transactions — ของจริงแก้ไข/ลบได้
--      ผ่าน PATCH/DELETE /api/transactions/{id} (ดู PRD §6, §3.3) —
--      เพิ่ม updated_at ไว้เห็นว่าแถวไหนเคยถูกแก้
--   5. ปรับนิยาม meta/amount ของ transaction ประเภท Adjust ให้ตรงกันทั้ง
--      ไฟล์ (เดิมมี 2 shape ขัดกันระหว่าง comment ตาราง กับ F1 import)
--
-- เปลี่ยนจาก v5 (auth implementation): เพิ่มตาราง refresh_tokens —
--   CLAUDE.md ระบุ "15-min access token + refresh token" แต่ v5 ไม่มีที่เก็บ
--   refresh token เลย เพิ่มตารางนี้เพื่อให้ revoke/rotate ได้จริง (เก็บแค่
--   hash ของ token ไม่เก็บ raw value เหมือนหลักการเดียวกับ password_hash)
--
-- เปลี่ยนจาก v6 (UUID v7): ทุกตาราง id เปลี่ยนจาก gen_random_uuid() (v4,
--   สุ่มล้วน) เป็น uuidv7() (มี timestamp นำหน้า 48 bit) — กัน B-tree index
--   ของ primary key กระจาย/บวมตอน insert เยอะๆ เพราะแถวใหม่จะเรียงต่อท้าย
--   index เกือบเป็นลำดับเหมือน auto-increment แต่ยัง unique ทั่วโลกเหมือนเดิม
--   สำคัญกับตาราง transactions/positions ที่จะสะสมข้อมูลหลายปี — ใช้ uuidv7()
--   ของ Postgres 18 core ได้เลย ไม่ต้องพึ่ง extension แล้ว (ตัด pgcrypto ออก
--   เพราะเป็น dependency เดียวที่เคยใช้ gen_random_uuid()) — หมายเหตุ: ก่อน
--   หน้านี้ EF Core migration ไม่เคยใส่ default นี้ลง DB จริงเลย (ตรวจพบตอนแก้)
--   ของเดิมพึ่งแต่แอปฝั่ง .NET generate id เองก่อน insert ทุกครั้ง
--
-- เปลี่ยนจาก v7 (F7 Backtest + Phase 2 price data, 2026-09-17 — migration
--   `AddPriceDataAndBacktestScenarios` apply แล้วกับ local dev DB; F7a ใช้งานได้จริง
--   F7b/F7c (backtest_scenarios) ยังเป็น design รอ 2b):
--   1. เพิ่ม price_series + price_history (ตาราง 8-9) — instrument master +
--      ราคาปิดย้อนหลัง เป็น "shared reference data" ตารางแรกของระบบ
--      (owner_user_id NULL = global) ดู comment ที่ตาราง + PRD §3.7
--   2. assets.price_series_id (nullable FK) ผูก asset กับ series ราคาตลาด
--   3. เพิ่ม backtest_scenarios (ตาราง 10) — config backtest ที่บันทึกไว้
--      (user-scoped ปกติ)
--   4. เพิ่ม view v_asset_own_prices — positions.price ต่อ asset เป็น fallback
--      series สำหรับ backtest จากข้อมูลที่ผู้ใช้กรอกเอง
--   ที่มา: backtest ต้องมีราคาย้อนหลังที่ไม่ผูกกับ position ของผู้ใช้
--   (benchmark, สินทรัพย์ที่ไม่เคยถือ, วันที่ไม่ได้จด) และ Phase 2 auto-price
--   ต้องการที่เก็บแบบเดียวกันอยู่แล้ว — ดู doc/backtest-research.md
-- ============================================================

-- ---------- 1. users ----------
CREATE TABLE users (
    id              uuid PRIMARY KEY DEFAULT uuidv7(),
    email           text NOT NULL UNIQUE,
    password_hash   text NOT NULL,
    display_name    text NOT NULL,
    base_currency   char(3) NOT NULL DEFAULT 'THB',
    created_at      timestamptz NOT NULL DEFAULT now()
);

-- ---------- 2. portfolios (ตัวแทนแต่ละที่: SCBS, TTB, Bitkub, ...) ----------
CREATE TABLE portfolios (
    id          uuid PRIMARY KEY DEFAULT uuidv7(),
    user_id     uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    name        text NOT NULL,                       -- "SCBS", "TTB", "Bitkub", "GSB"
    type        text NOT NULL CHECK (type IN
                  ('Broker','Bank','AssetMgmt','CryptoExchange',
                   'P2P','GoldShop','Other')),
    sort_order  int  NOT NULL DEFAULT 0,
    is_active   boolean NOT NULL DEFAULT true,
    created_at  timestamptz NOT NULL DEFAULT now(),
    UNIQUE (user_id, name)
);
CREATE INDEX ix_portfolios_user ON portfolios(user_id);

-- ---------- 3. assets (สิ่งที่ถือใน portfolio — master data) ----------
-- 1 แถวใน Excel = 1 asset เช่น "Port Book-A", "T-TSB", "BTC", "ออมทอง GS4177"
CREATE TABLE assets (
    id              uuid PRIMARY KEY DEFAULT uuidv7(),
    portfolio_id    uuid NOT NULL REFERENCES portfolios(id) ON DELETE CASCADE,
    user_id         uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                    -- denormalized จาก portfolio.user_id เพื่อให้ EF Core
                    -- global query filter (PRD §7) ผูก UserId ได้ตรงๆ
    name            text NOT NULL,                   -- "Port Book-A", "T-TSB / ES-TSB"
    ticker          text,                            -- NULL ได้ (เงินฝาก, Port รวม)
    category        text NOT NULL CHECK (category IN
                      ('StockPort','MutualFund','RMF','LTF_SSF',
                       'FixedIncome','Deposit','Crypto','GoldSaving',
                       'Lottery','CashOnHand','P2PLending','PortCash')),
    unit            text NOT NULL DEFAULT 'THB'
                      CHECK (unit IN ('THB','Share','Gram','Coin')),
    yield_rate_pct  numeric(6,3),                    -- ปันผล/ดอกเบี้ย % (projected)
    maturity_date   date,                            -- หุ้นกู้ / สลาก / LTF
    notes           text,
    is_active       boolean NOT NULL DEFAULT true,
    price_series_id uuid REFERENCES price_series(id) ON DELETE SET NULL,
                    -- (v8) series ราคาตลาดของ asset นี้ — NULL ได้ (เงินฝาก,
                    -- Port รวม, หรือยังไม่ผูก) Phase 2 ใช้อัปเดตราคาอัตโนมัติ,
                    -- F7 ใช้เป็นราคาย้อนหลังของขานั้น — ตาราง price_series
                    -- นิยามอยู่ท้ายไฟล์ (ข้อ 8) ตอนรัน DDL จริงต้อง CREATE
                    -- price_series ก่อน หรือ ALTER TABLE ADD COLUMN ทีหลัง
    created_at      timestamptz NOT NULL DEFAULT now(),
    UNIQUE (portfolio_id, name)
);
CREATE INDEX ix_assets_portfolio ON assets(portfolio_id);
CREATE INDEX ix_assets_user ON assets(user_id);
CREATE INDEX ix_assets_price_series ON assets(price_series_id)
    WHERE price_series_id IS NOT NULL;

-- ---------- 4. transactions (ต้นทาง — event, correctable) ----------
-- หมายเหตุ: ไม่ใช่ append-only แบบเข้มงวด — UI/API (PATCH/DELETE
-- /api/transactions/{id}, ดู PRD §6, §3.3) อนุญาตแก้/ลบรายการที่กรอกผิด
-- โดยตรง ไม่สร้าง compensating entry ใหม่ — updated_at ไว้บอกว่าแถวไหน
-- เคยถูกแก้ (ไม่เก็บ full history ของการแก้แต่ละครั้ง — ถ้าต้องการ audit
-- ระดับนั้นให้เพิ่ม audit table แยกในอนาคต)
CREATE TABLE transactions (
    id              uuid PRIMARY KEY DEFAULT uuidv7(),
    portfolio_id    uuid NOT NULL REFERENCES portfolios(id) ON DELETE CASCADE,
    user_id         uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                    -- denormalized จาก portfolio.user_id
    asset_id        uuid REFERENCES assets(id) ON DELETE CASCADE,
                    -- NULL ได้: รายการระดับ portfolio เช่น โอนเงินเข้า-ออก
    txn_date        date NOT NULL,
    type            text NOT NULL CHECK (type IN
                      ('Buy','Sell','Deposit','Withdraw',
                       'Dividend','Interest','Fee','Adjust')),
    quantity        numeric(24,10),      -- Buy/Sell: จำนวนหน่วย
    price           numeric(18,6),       -- Buy/Sell: ราคาต่อหน่วย
    fee             numeric(18,2) NOT NULL DEFAULT 0,
    amount          numeric(18,2) NOT NULL,
                    -- มูลค่าเงินของรายการ ต่อ type:
                    --   Buy/Sell   = qty×price+fee
                    --   Deposit/Withdraw/Dividend/Interest/Fee = เงินที่เข้า/ออกจริง
                    --   Adjust     = market_value ใหม่หลังปรับ (ค่าเดียวกับที่เขียนลง
                    --                positions.market_value ของแถวนี้ — ทำให้ amount
                    --                มีนิยามเดียวครบทุก type ไม่มีกรณีเว้นว่าง)
    realized_gain   numeric(18,2),       -- คำนวณตอน Sell
    transfer_group_id uuid,              -- ผูกคู่ txn ที่เกิดจากเหตุการณ์เดียวกัน:
                                         --   ปันผล = Dividend (ต้นทาง) + Deposit (เงินสดปลายทาง)
                                         --   โอนเงิน = Withdraw + Deposit
    meta            jsonb,               -- Adjust: { "changes": { "<field>": {"old":.., "new":..}, ... },
                                         --            "source": "manual" | "excel_import", "approximate": bool }
                                         --            -- 1 Adjust txn เก็บ "ทุก" ฟิลด์ที่เปลี่ยนในการบันทึกครั้งนั้น
                                         --            -- (เช่น แก้ quantity+price พร้อมกัน = 1 txn ไม่ใช่ 2)
                                         -- Dividend: { "gross", "tax", "dps", "units", "dividend_event_id" }
    note            text,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now()   -- bump ทุกครั้งที่ PATCH
);
CREATE INDEX ix_transactions_portfolio ON transactions(portfolio_id, txn_date DESC);
CREATE INDEX ix_transactions_asset ON transactions(asset_id, txn_date DESC);
CREATE INDEX ix_transactions_user ON transactions(user_id);
CREATE INDEX ix_transactions_transfer_group ON transactions(transfer_group_id)
    WHERE transfer_group_id IS NOT NULL;

-- ---------- 5. dividend_events (ประกาศปันผล/ดอกเบี้ย → generate txn) ----------
-- ผู้ใช้ key ข้อมูลประกาศ (XD, วันจ่าย, ปันผล/หน่วย, % หักภาษี)
-- แล้วระบบ generate ให้:
--   units = quantity ของ position ล่าสุด ≤ xd_date (carry-forward)
--   gross = units × amount_per_unit
--   net   = gross × (1 − tax_rate_pct/100)
--   → สร้างคู่ txn (transfer_group เดียวกัน):
--     [1] Dividend/Interest บน asset ต้นทาง (amount = net, ไม่แตะ position)
--     [2] Deposit เข้า cash_asset_id (upsert position ของบัญชีเงินสด)
CREATE TABLE dividend_events (
    id               uuid PRIMARY KEY DEFAULT uuidv7(),
    asset_id         uuid NOT NULL REFERENCES assets(id) ON DELETE CASCADE,
    user_id          uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                     -- denormalized จาก asset.user_id
    xd_date          date NOT NULL,
    pay_date         date NOT NULL,
    amount_per_unit  numeric(18,6) NOT NULL,
    tax_rate_pct     numeric(5,2) NOT NULL DEFAULT 10.00,
                     -- หุ้น/กองทุน 10%, ดอกเบี้ยเงินฝาก 15%
    cash_asset_id    uuid REFERENCES assets(id) ON DELETE SET NULL,
                     -- บัญชีเงินสดที่เงินเข้า (NULL = ยังไม่ระบุ)
    status           text NOT NULL DEFAULT 'Pending'
                       CHECK (status IN ('Pending','Generated','Skipped')),
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    UNIQUE (asset_id, xd_date)
);
CREATE INDEX ix_dividend_events_pay ON dividend_events(pay_date) WHERE status = 'Pending';
CREATE INDEX ix_dividend_events_user ON dividend_events(user_id);

-- ---------- 6. positions (ผลสรุป ณ วันที่สนใจ) ----------
-- Transaction สุดท้ายจะถูก "บันทึกลง" เป็น position ของวันนั้น:
--   - กรอก transaction / adjust → ระบบคำนวณ state ใหม่แล้ว UPSERT
--     position row ของ (asset, วันนั้น)
--   - สถานะปัจจุบัน = position ล่าสุดของแต่ละ asset (ดู v_current_positions)
--   - Sparse: ไม่มี event วันไหน ก็ไม่มี row วันนั้น (carry-forward ตอนอ่าน)
CREATE TABLE positions (
    id             uuid PRIMARY KEY DEFAULT uuidv7(),
    asset_id       uuid NOT NULL REFERENCES assets(id) ON DELETE CASCADE,
    user_id        uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                   -- denormalized จาก asset.user_id
    as_of_date     date NOT NULL,                    -- วันที่สนใจ
    quantity       numeric(24,10),                   -- NULL ได้ (เงินฝากตามมูลค่า)
    total_cost     numeric(18,2),                    -- ต้นทุนรวม (บาท) ที่ใช้จริง = is_cost_manual ? manual_total_cost : calc_total_cost
    average_cost   numeric(18,6),                    -- ต้นทุนเฉลี่ยต่อหน่วยที่ใช้จริง (= total_cost / quantity หรือค่าที่ผู้ใช้พิมพ์เอง)
    calc_total_cost numeric(18,2),                   -- ค่าที่ระบบคำนวณเอง (lot / carry-forward ปรับตามจำนวน) = โหมด Auto
    manual_total_cost numeric(18,2),                 -- ค่าที่ผู้ใช้ปรับเอง (จำไว้แม้สลับกลับ Auto) = โหมด Manual
    is_cost_manual boolean NOT NULL DEFAULT false,   -- true = ใช้ manual_total_cost, false = ใช้ calc_total_cost
    price          numeric(18,6),                    -- ราคาตลาดที่ใช้คำนวณ
    market_value   numeric(18,2) NOT NULL,           -- มูลค่า ณ วันนั้น (ฟิลด์บังคับเดียว)
    note           text,
    created_at     timestamptz NOT NULL DEFAULT now(),
    UNIQUE (asset_id, as_of_date)                    -- ซ้ำวันเดียวกัน = UPSERT ทับ
);
CREATE INDEX ix_positions_lookup ON positions(asset_id, as_of_date DESC);
CREATE INDEX ix_positions_date ON positions(as_of_date);
CREATE INDEX ix_positions_user ON positions(user_id);

-- กติกาการสรุป transaction → position (application layer):
--   Buy   : qty' = qty + buy_qty
--           avg' = (qty×avg + buy_qty×price + fee) / qty'
--   Sell  : qty' = qty − sell_qty  (avg ไม่เปลี่ยน)
--           realized_gain = (price − avg) × sell_qty − fee  → เก็บลง txn
--   Adjust: set ค่าใหม่ตรงๆ + เก็บทุกฟิลด์ที่เปลี่ยนใน txn.meta.changes
--           (1 บันทึก = 1 Adjust txn แม้แก้หลายฟิลด์พร้อมกัน) +
--           txn.amount = market_value ใหม่หลัง UPSERT
--   ทุกกรณีจบด้วย UPSERT positions(asset, txn_date) ใน DB txn เดียวกัน
--
-- Partial Adjust (แก้แค่บางฟิลด์ เช่น price อย่างเดียว):
--   ต้อง carry-forward ฟิลด์ที่ไม่ได้แก้จาก position ล่าสุดของ asset นั้น
--   มาก่อน คำนวณ market_value ใหม่ แล้วค่อย UPSERT — ห้าม insert ฟิลด์ที่
--   ไม่ได้แก้เป็น NULL (จะทำให้ position row นั้นข้อมูลหายบางส่วน)
--
-- ข้อจำกัด — ไม่มี cascade เมื่อแก้ไขย้อนหลัง:
--   position ของแต่ละวันถูก "บันทึกลง" ตรงๆ ไม่ได้ derive จาก replay
--   transactions ทั้งหมดใหม่ทุกครั้ง ดังนั้นแก้ไข/ลบ txn ของวันย้อนหลัง
--   จะไม่ทำให้ position ของวันหลังจากนั้น recalculate อัตโนมัติ
--   (กระทบมากสุดกับ Buy/Sell ที่ carry total_cost ต่อกัน) —
--   แอปต้องเตือนผู้ใช้เมื่อแก้ไข/ลบ txn ที่ไม่ใช่ของวันล่าสุด

-- ---------- 7. refresh_tokens (สำหรับ JWT refresh + revoke) ----------
-- raw refresh token ส่งกลับให้ client แค่ครั้งเดียวตอนออก ไม่เก็บ raw value
-- เก็บแค่ token_hash (SHA-256) เหมือนหลักการเดียวกับ users.password_hash
-- Rotation: ตอน refresh สำเร็จ ออก token ใหม่ + revoke ตัวเก่า (revoked_at)
-- แล้วผูก replaced_by_id ไว้ตาม chain เพื่อ audit/detect token reuse
CREATE TABLE refresh_tokens (
    id               uuid PRIMARY KEY DEFAULT uuidv7(),
    user_id          uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    token_hash       text NOT NULL,
    expires_at       timestamptz NOT NULL,
    created_at       timestamptz NOT NULL DEFAULT now(),
    revoked_at       timestamptz,
    replaced_by_id   uuid REFERENCES refresh_tokens(id),
    UNIQUE (token_hash)
);
CREATE INDEX ix_refresh_tokens_user ON refresh_tokens(user_id);

-- ---------- 8. price_series (instrument master — v8) ----------
-- Shared reference data ตารางแรกของระบบ: ราคา SET/NAV/ทอง วันเดียวกัน
-- เหมือนกันทุก user ไม่มีเหตุผลต้อง fetch/เก็บซ้ำต่อคน
--   owner_user_id NULL     = global (สร้างโดย fetcher / ระบบ)
--   owner_user_id NOT NULL = series ส่วนตัวที่ผู้ใช้ upload CSV เอง
-- EF Core query filter ของตารางนี้ (นิยามใน AppDbContext.OnModelCreating
-- ตามกฎเดิม) = owner_user_id IS NULL OR owner_user_id = current user
-- symbol convention: '<SOURCE>:<id>' เช่น 'YAHOO:PTT.BK', 'YAHOO:^SET.BK',
--   'SECFUND:<proj_id>', 'BITKUB:BTC_THB', 'GOLD:BAR965_SELL',
--   'RATE:DEPOSIT_1Y', 'CSV:SET_TRI'
CREATE TABLE price_series (
    id               uuid PRIMARY KEY DEFAULT uuidv7(),
    owner_user_id    uuid REFERENCES users(id) ON DELETE CASCADE,
    symbol           text NOT NULL,
    name             text NOT NULL,                  -- "PTT", "SET TRI", "ทองแท่ง 96.5% รับซื้อ"
    kind             text NOT NULL CHECK (kind IN
                       ('Stock','Index','Fund','Crypto','Gold','Rate','Other')),
    currency         char(3) NOT NULL DEFAULT 'THB',
    source           text NOT NULL CHECK (source IN
                       ('Csv','Yahoo','SecFund','Bitkub','GoldTraders',
                        'Rate','OwnPositions')),
    is_total_return  boolean NOT NULL DEFAULT false,
                     -- true = รวมปันผล reinvest (เช่น SET TRI) — engine ต้องเตือน
                     -- เมื่อขาใดเป็น price-only เพราะผลตอบแทนระยะยาวจะต่ำกว่าจริง
    fetch_config     jsonb,                          -- parameter เฉพาะ source:
                     --   Yahoo:   {"symbol": "PTT.BK"}
                     --   SecFund: {"proj_id": "M0123_2560"}
                     --   Bitkub:  {"symbol": "BTC_THB"}
                     --   Rate:    {"annual_pct": 1.5}  (ถ้าคงที่ ไม่ต้องมี history)
    last_fetched_at  timestamptz,
    created_at       timestamptz NOT NULL DEFAULT now(),
    UNIQUE (owner_user_id, symbol)
    -- หมายเหตุ: UNIQUE ใน Postgres ถือ NULL ไม่ซ้ำกัน ดังนั้น global symbol ซ้ำ
    -- ได้ในทางทฤษฎี — ให้ app layer เช็ค uniqueness ของ global symbol เอง
    -- (pattern เดียวกับ DuplicateNameException ของ F1) หรือใช้
    -- UNIQUE NULLS NOT DISTINCT (Postgres 15+) ตอนทำ migration จริง
);
CREATE INDEX ix_price_series_owner ON price_series(owner_user_id);

-- ---------- 9. price_history (ราคาปิดย้อนหลัง — v8) ----------
-- เก็บแค่ close ไม่เก็บ OHLC — backtest engine ทำงานบน monthly bar (close
-- สิ้นเดือน forward-fill) ไม่ต้องใช้ intraday
-- ไม่มี user_id — เข้าถึงผ่าน series เท่านั้น (tenancy ตัดสินที่ price_series)
-- สำหรับ kind = 'Rate': close = % ต่อปี (engine ทบต้นรายเดือนเอง)
-- สำหรับทอง: close = บาทต่อกรัม (ให้ตรงกับ assets.unit = 'Gram')
CREATE TABLE price_history (
    series_id   uuid NOT NULL REFERENCES price_series(id) ON DELETE CASCADE,
    price_date  date NOT NULL,
    close       numeric(18,6) NOT NULL,
    source      text NOT NULL,                       -- provenance ต่อแถว ('Csv' | 'Yahoo' | ...)
                                                     -- แถวจาก CSV กับจาก API ปนกันใน series
                                                     -- เดียวได้ (CSV backfill ประวัติ, API เติมต่อ)
    PRIMARY KEY (series_id, price_date)              -- upsert on conflict = import ซ้ำได้ (idempotent)
);

-- ---------- 10. backtest_scenarios (config ที่บันทึกไว้ — v8) ----------
-- user-scoped ปกติ (query filter ใน AppDbContext เหมือน 5 ตารางเดิม)
-- เก็บแค่ config — ผลลัพธ์ไม่ persist เพราะราคาย้อนหลังถูกเติม/แก้ได้
-- ตลอด (คำนวณใหม่ทุกครั้งที่เปิด ถูกกว่าการจัดการ cache invalidation)
CREATE TABLE backtest_scenarios (
    id          uuid PRIMARY KEY DEFAULT uuidv7(),
    user_id     uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    name        text NOT NULL,
    config      jsonb NOT NULL,                      -- body ของ POST /api/backtest/run:
                                                     -- { "mode": "Strategy" | "Counterfactual",
                                                     --   "from", "to", "initialAmount",
                                                     --   "monthlyContribution",
                                                     --   "legs": [{"seriesId"|"assetId", "weightPct"}],
                                                     --   "rebalance": {"rule": "None|Monthly|Quarterly|Yearly|Threshold", "thresholdPct"},
                                                     --   "feePct", "benchmarkSeriesId",
                                                     --   "riskFreeSeriesId", "compareActual": bool }
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    UNIQUE (user_id, name)
);
CREATE INDEX ix_backtest_scenarios_user ON backtest_scenarios(user_id);

-- ---------- gold_purchases (FinNuxtV2, 2026-11) ----------
-- ใบเสร็จการออมทองรายเดือน: เก็บสิ่งที่ transaction ไม่มี (เงินที่จ่าย, ราคาต่อบาททอง, เลขอ้างอิงออเดอร์)
-- ตัวเลขการเงินจริง (Position/lot/dashboard) ยังมาจาก Buy transaction ที่ผูกอยู่ (transaction_id)
-- ลบ transaction -> ใบเสร็จถูกลบตาม (ON DELETE CASCADE); grams = amount_paid / price_per_baht * 15.244
CREATE TABLE gold_purchases (
    id             uuid PRIMARY KEY,
    user_id        uuid NOT NULL,
    asset_id       uuid NOT NULL REFERENCES assets(id) ON DELETE CASCADE,
    transaction_id uuid NOT NULL REFERENCES transactions(id) ON DELETE CASCADE,
    purchase_date  date NOT NULL,
    amount_paid    numeric(18,2) NOT NULL,
    price_per_baht numeric(18,2) NOT NULL,
    grams          numeric(18,4) NOT NULL,
    external_ref   varchar(100),
    note           text,
    created_at     timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_gold_purchases_user_asset_date ON gold_purchases(user_id, asset_id, purchase_date);
CREATE UNIQUE INDEX ux_gold_purchases_user_ref ON gold_purchases(user_id, external_ref) WHERE external_ref IS NOT NULL;

-- ---------- (ตัดตาราง tax_lots ออก) ----------
-- Tax lot ของ RMF/SSF/LTF = derived จาก Buy transactions (GROUP BY ปีซื้อ)
-- ประวัติจาก Excel ("2017/2023 Cost: 30,500 Avg: 10.9618") ให้ import
-- เป็น Buy txn รายปี (txn_date ≈ 31 Dec ปีนั้น, meta: {"approximate": true})
-- ดู v_tax_lots ท้ายไฟล์

-- ============================================================
-- View: สถานะปัจจุบัน = position ล่าสุดของแต่ละ asset
-- (ใช้ทำหน้า overview + stale indicator จาก as_of_date)
-- ============================================================
CREATE VIEW v_current_positions AS
SELECT
    p.user_id,
    p.id             AS portfolio_id,
    p.name           AS portfolio_name,
    a.id             AS asset_id,
    a.name           AS asset_name,
    a.category,
    a.unit,
    cp.as_of_date    AS last_updated,     -- stale indicator
    cp.quantity,
    cp.total_cost,
    cp.price,
    cp.market_value,
    CASE WHEN cp.total_cost IS NOT NULL
         THEN cp.market_value - cp.total_cost
    END AS unrealized_gain
FROM assets a
JOIN portfolios p ON p.id = a.portfolio_id
LEFT JOIN LATERAL (
    SELECT as_of_date, quantity, total_cost, price, market_value
    FROM positions
    WHERE asset_id = a.id
    ORDER BY as_of_date DESC
    LIMIT 1
) cp ON true
WHERE a.is_active AND p.is_active;

-- ============================================================
-- View: Net Worth Timeline แบบ carry-forward
-- ทุกวันที่มี position ใดๆ ถูกบันทึก → sum "position ล่าสุดของ
-- แต่ละ asset ณ วันนั้นหรือก่อนหน้า"
--
-- ตั้งใจ "ไม่" filter is_active ที่นี่ (ต่างจาก v_current_positions):
-- Open Question #2 เลือก archive ด้วย is_active=false แทนการลบ
-- เพื่อให้ Net Worth ย้อนหลังยังถูกต้อง — ถ้า filter is_active ในนี้
-- พอ archive asset ปุ๊บ มูลค่าย้อนหลังทุกวันของ asset นั้นจะหายไปด้วย
-- ทันที ขัดกับเจตนาของการ archive
-- ============================================================
CREATE VIEW v_portfolio_timeline AS
WITH event_dates AS (
    SELECT DISTINCT pf.user_id, po.as_of_date
    FROM positions po
    JOIN assets a      ON a.id  = po.asset_id
    JOIN portfolios pf ON pf.id = a.portfolio_id
)
SELECT
    d.user_id,
    d.as_of_date,
    SUM(cf.market_value) AS total_value
FROM event_dates d
JOIN portfolios pf ON pf.user_id = d.user_id
JOIN assets a ON a.portfolio_id = pf.id
LEFT JOIN LATERAL (
    SELECT market_value
    FROM positions
    WHERE asset_id = a.id
      AND as_of_date <= d.as_of_date
    ORDER BY as_of_date DESC
    LIMIT 1
) cf ON true
GROUP BY d.user_id, d.as_of_date;

-- ============================================================
-- View: เงินลงทุนสะสม (contributions) — แยกว่าพอร์ตโต
-- เพราะ "เติมเงิน" หรือ "ราคาขึ้น" (จาก transactions)
--
-- 1 row ต่อ (user_id, txn_date) เท่านั้น — aggregate เป็นรายวันใน
-- daily CTE ก่อนค่อยทำ window SUM สะสม กัน row ซ้ำเวลามีหลาย
-- transaction ในวันเดียวกัน (ถ้าไม่ทำ window function เฉยๆ จะออก
-- 1 row ต่อ transaction ไม่ใช่ต่อวัน)
--
-- Future decision (ไม่ fix ตอนนี้): สูตรนี้นับทั้ง Buy และ Deposit
-- เป็น "เงินเข้าใหม่" ถ้าเงินถูก Deposit เข้าบัญชีเงินสด (เช่น
-- PortCash) แล้วค่อยเอาไปกรอก Buy ทีหลัง จะถูกนับซ้ำ 2 ครั้ง
-- (Withdraw+Deposit ของการโอนเงินระหว่าง portfolio หักล้างกันเองพอดี
-- จึงไม่กระทบ) ต้องตัดสินใจก่อนใช้ view นี้ทำกราฟจริงว่าจะแยก
-- "เงินเข้าใหม่จากภายนอก" ออกจาก "ย้ายเงินภายในระบบ" ยังไง — ตัวเลือก
-- คือผูก Buy กับ Deposit ต้นทางผ่าน transfer_group_id เหมือนที่ทำกับ
-- Dividend/โอนเงิน แล้วไม่นับ Buy ที่มี transfer_group_id ซ้ำกับ Deposit
-- ============================================================
CREATE VIEW v_cumulative_contributions AS
WITH daily AS (
    SELECT
        pf.user_id,
        t.txn_date,
        SUM(CASE t.type
              WHEN 'Buy'      THEN t.amount
              WHEN 'Deposit'  THEN t.amount
              WHEN 'Sell'     THEN -t.amount
              WHEN 'Withdraw' THEN -t.amount
              ELSE 0
            END) AS daily_net
    FROM transactions t
    JOIN portfolios pf ON pf.id = t.portfolio_id
    GROUP BY pf.user_id, t.txn_date
)
SELECT
    user_id,
    txn_date,
    SUM(daily_net) OVER (PARTITION BY user_id ORDER BY txn_date) AS net_invested
FROM daily;

-- ============================================================
-- View: Tax lots ของกองทุนลดหย่อนภาษี — derived จาก Buy txns
-- maturity year คำนวณใน app layer เพราะกฎต่างกันต่อประเภท:
--   LTF = ปีซื้อ + 7 ปีปฏิทิน, SSF = วันซื้อ + 10 ปีเต็ม,
--   RMF = อายุ 55 + ถือครบ 5 ปี (ต้องรู้วันเกิดผู้ใช้)
-- หมายเหตุ: view นี้เป็นยอดซื้อ gross ต่อปี — การหัก lot ที่ขาย
-- ไปแล้ว (FIFO) เป็น logic ฝั่ง .NET ตอนทำ Sell ใน Phase ถัดไป
--
-- Decision (2026-11, FinNuxtV2): Sell txn เก็บการตัด lot ใน meta.allocations
-- [{lotTxnId, quantity, unitCost}] (lotTxnId=null = ยอดยกมา) — ไม่เพิ่ม column/ตาราง
-- คำนวณใน .NET: Application/Common/LotMath.cs
-- ============================================================
CREATE VIEW v_tax_lots AS
SELECT
    a.id                                AS asset_id,
    a.portfolio_id,
    a.name                              AS asset_name,
    a.category,
    EXTRACT(YEAR FROM t.txn_date)::int  AS purchase_year,
    SUM(t.amount)                       AS cost_amount,
    SUM(t.quantity)                     AS units,
    CASE WHEN SUM(t.quantity) > 0
         THEN SUM(t.amount) / SUM(t.quantity)
    END                                 AS avg_cost_per_unit,
    bool_or(COALESCE((t.meta->>'approximate')::boolean, false)) AS has_approximate_dates
FROM transactions t
JOIN assets a ON a.id = t.asset_id
WHERE t.type = 'Buy'
  AND a.category IN ('RMF','LTF_SSF')
GROUP BY a.id, a.portfolio_id, a.name, a.category,
         EXTRACT(YEAR FROM t.txn_date);

-- ============================================================
-- View (v8): ราคาที่ผู้ใช้เคยกรอกเองใน positions ต่อ asset —
-- fallback price series สำหรับ backtest (F7) เมื่อ asset ไม่ได้ผูก
-- price_series_id — sparse (มีเฉพาะวันที่ผู้ใช้จด) engine ต้อง
-- forward-fill รายเดือนและติด warning ว่าเป็นข้อมูลกรอกมือ
-- มี user_id → handler ต้อง .Where(UserId == current) เองเหมือน view อื่น
-- (keyless view ไม่ได้รับ query filter อัตโนมัติ ดู handoff20260729 §6)
-- ============================================================
CREATE VIEW v_asset_own_prices AS
SELECT
    user_id,
    asset_id,
    as_of_date  AS price_date,
    price       AS close
FROM positions
WHERE price IS NOT NULL;
