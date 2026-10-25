# Research: Backtesting สำหรับ Portfolio Tracker

> เอกสารประกอบการตัดสินใจออกแบบ F7 (Backtest & Performance) — สรุปแหล่งข้อมูลราคาย้อนหลังของสินทรัพย์ไทย, ทางเลือก engine, methodology และ pitfalls ที่ต้องระวัง วันที่ค้นคว้า 2026-09-17 (ลิงก์/พฤติกรรม API อาจเปลี่ยน ให้ยืนยันอีกครั้งตอน implement)

---

## 1. Backtest ในบริบทของแอปนี้หมายถึงอะไร

ตัดสินใจกับผู้ใช้แล้วว่าต้องการครบ 3 แบบ (ลำดับความสำคัญตามนี้):

| รหัส | ชื่อ | คำถามที่ตอบ | ข้อมูลที่ต้องมี |
|---|---|---|---|
| **F7a** | Actual Performance Analytics | พอร์ตจริงของฉันทำผลตอบแทนเท่าไหร่ (TWR / XIRR / max drawdown / รายปี) | `v_portfolio_timeline` + transaction ประเภท Deposit/Withdraw (external cash flow) — **ไม่ต้องมีราคาย้อนหลังใหม่** |
| **F7b** | Strategy / Allocation Backtest | ถ้าถือพอร์ตสัดส่วน X/Y/Z, DCA เดือนละ N, rebalance ทุก Q ตั้งแต่ปี P จะเป็นยังไง เทียบ benchmark | **ราคาย้อนหลังต่อ instrument** (ตาราง `price_series` / `price_history` ใหม่) |
| **F7c** | Counterfactual on own history | ถ้าเอาเงินที่ฉันใส่จริงทุกเดือน ไปลง allocation แบบอื่นแทน จะต่างจากพอร์ตจริงเท่าไหร่ | ทั้งสองอย่างข้างบน (contribution จาก `v_cumulative_contributions` + ราคาย้อนหลัง) |

F7a เป็น baseline ของอีกสองตัว (ผลลัพธ์ F7b/F7c ต้องเทียบกับ "พอร์ตจริง" ได้บนกราฟเดียวกัน)

**ข้อค้นพบสำคัญจากการรีวิวโค้ด/เอกสารปัจจุบัน**

1. **ระบบไม่มีราคาย้อนหลังเลย** — ราคาที่มีคือ `positions.price` ที่ผู้ใช้กรอกมือรายเดือน เฉพาะ asset ที่ถืออยู่ เฉพาะวันที่จด ใช้ backtest สินทรัพย์ที่ไม่เคยถือหรือ benchmark ไม่ได้ → ต้องมี price store แยกจาก position (และเป็นตารางเดียวกับที่ Phase 2 auto-price ต้องใช้อยู่แล้ว)
2. **แยก "เงินใหม่" ออกจาก "ผลตอบแทน" ไม่ได้** — Adjust-first ทำให้ "เงินฝาก 100,000 → 110,000" เป็น `Adjust` แถวเดียว ไม่รู้ว่าเป็นดอกเบี้ยหรือเติมเงิน `v_cumulative_contributions` นับเฉพาะ txn ประเภท Buy/Deposit/Sell/Withdraw ซึ่งหน้า Update Entry ไม่เคยเขียนเลย → TWR/XIRR ของพอร์ตจริง (F7a) และ F7c คำนวณถูกไม่ได้จนกว่าจะมีการ tag external cash flow (ดู PRD §3.3 / F2 ที่แก้เพิ่ม)
3. ของที่มีอยู่แล้วและใช้ต่อได้ตรงๆ: `v_portfolio_timeline` (เส้น Net Worth carry-forward รวม asset ที่ archive แล้ว — ถูกต้องสำหรับประวัติ), `DashboardQueries.GetActivePositionsAsOf` (pattern หา position ณ วันที่), pattern vertical slice + handler DI, `NetWorthLineChart.vue`

---

## 2. แหล่งข้อมูลราคาย้อนหลังของสินทรัพย์ไทย

| ประเภทสินทรัพย์ | แหล่ง | การเข้าถึง | หมายเหตุ / ข้อจำกัด |
|---|---|---|---|
| หุ้น SET, ดัชนี SET/SET50/SET100 | Yahoo Finance สัญลักษณ์ `.BK` เช่น `PTT.BK`, `^SET.BK` ([ตัวอย่างหน้า history](https://finance.yahoo.com/quote/%5ESET.BK/history/)) | JSON chart API ไม่เป็นทางการ (`query1.finance.yahoo.com/v8/finance/chart/{symbol}?period1=&period2=&interval=1d`) ไม่ต้องใช้ key | เป็น **price index** ไม่รวมปันผล (ไม่ใช่ total return) ครอบคลุมหุ้นไทยดี แต่กองทุนไทยแทบไม่มี — เหมาะเป็น fetcher ตัวแรก |
| SET official EOD / **SET TRI** | [SET SMART Marketplace](https://www.set.or.th/en/services/connectivity-and-data/data/smart-marketplace), [Settrade Open API](https://theerapatcha.medium.com/trading-thai-stock-market-using-settrade-open-api-58e4b3cebb81), [หน้า SET TRI](https://www.set.or.th/en/market/index/tri/profile), [Investing.com SET TRI](https://www.investing.com/indices/set-tri-historical-data) | ต้องลงทะเบียน / ดาวน์โหลด CSV มือ | **TRI คือ benchmark ที่ถูกต้องสำหรับหุ้น** (รวมปันผล reinvest) รอบแรกเอาเข้าผ่าน CSV import ก่อน |
| กองทุนรวมไทย (NAV) | SEC Open API — `GET https://api.sec.or.th/FundDailyInfo/{proj_id}/dailynav/{nav_date}` ([portal](https://api-portal.sec.or.th/docs/services/fund-daily-info), [ตัวอย่าง project](https://github.com/Zummation/SEC-API)) | สมัคร key ฟรี ส่ง header `Ocp-Apim-Subscription-Key` มี product รวมตัวใหม่ `sec-openapi-normal` | 1 call ต่อกองต่อวัน → backfill ย้อนหลังต้องยิงหลาย call (ทำเป็น background job + cache ลง `price_history`) key เก็บใน `dotnet user-secrets` |
| ทองคำแท่ง 96.5% | สมาคมค้าทองคำ — HTML เท่านั้น ([goldtraders.or.th](https://www.goldtraders.or.th/), [ตัวอย่าง scraper](https://github.com/sSlotty/gold-price)) | scrape `classic.goldtraders.or.th` วันที่เป็น พ.ศ. | เปราะบาง (markup เปลี่ยน = พัง) มี spread ซื้อ/ขาย — **ใช้ราคารับซื้อคืน (ฝั่งที่ผู้ใช้ขายได้)** เพราะคือมูลค่าที่แปลงเป็นเงินได้จริง มี CSV fallback |
| Crypto (BTC/THB) | Bitkub public REST `GET https://api.bitkub.com/tradingview/history?symbol=BTC_THB&resolution=1D&from=&to=` ([docs](https://github.com/bitkub/bitkub-official-api-docs/blob/master/restful-api.md)) | public ไม่ต้อง key | response รูป TradingView UDF (`t/o/h/l/c/v` เป็น array) — **ยืนยัน parameter จริงตอน implement** (fetch เอกสารในเซสชันนี้ได้ 404) |
| เงินฝาก / หุ้นกู้ / สลาก / ตราสารตลาดเงิน | ไม่มีราคาตลาด | โมเดลเป็น **rate series** (`kind='Rate'` เก็บ % ต่อปี ทบต้นรายเดือน) | ทำให้ "เงินสด/ตราสารหนี้" เป็นขาหนึ่งใน allocation backtest ได้ และใช้เป็น risk-free rate ของ Sharpe |

**การเลือกของรอบแรก (ตกลงกับผู้ใช้):** CSV import + ราคาที่กรอกไว้ใน `positions` (view `v_asset_own_prices`) + fetcher Yahoo `.BK` ส่วน SEC NAV / Bitkub / goldtraders ออกแบบเป็น adapter (`IPriceSource`) แต่ implement ทีหลัง

---

## 3. Engine: เขียนเองหรือใช้ library

สำรวจ library ฝั่ง .NET: [SimpleBacktestLib](https://github.com/NotCoffee418/SimpleBacktestLib), [NetTrade](https://github.com/amusleh-spotware-com/NetTrade), [Quant.Infra.Net](https://github.com/memoryfraction/Quant.Infra.Net), QuantConnect Lean, [TuringTrader](https://www.turingtrader.org/)

ทั้งหมดเป็น **trade-signal / algo-trading engine** (bar รายวันหรือ tick, order, indicator, `double` ทั้งระบบ) สิ่งที่แอปนี้ต้องการคือ **allocation backtester บน monthly bar** ที่มี DCA + rebalancing — เป็นโค้ด C# ล้วนประมาณ 300–400 บรรทัด ใช้ `decimal` ได้ตรงตามกฎของโปรเจกต์ และ unit test ง่าย

**ตัดสินใจ: เขียนเอง** ใน `Application/Common/Finance/` (ไม่มี dependency ภายนอก, ไม่มี `double`) — library จะพาทั้ง `double`, dependency และ abstraction ผิดรูปเข้ามา

---

## 4. Methodology

อ้างอิง [headm/portfolio-tester](https://github.com/headm/portfolio-tester), [Portfolio Visualizer](https://www.portfoliovisualizer.com/backtest-portfolio), [PortfolioMetrics — key metrics](https://portfoliometrics.net/blog/key-metrics)

### 4.1 Bar และการจัดเรียงข้อมูล
- **Monthly bar** ใช้ close ของวันทำการสุดท้ายของเดือน (ตรงกับจังหวะข้อมูลของผู้ใช้ที่จดรายเดือน และตรงกับโมเดล sparse + carry-forward ของ `positions`) รายวันเป็น option ในอนาคต
- ทุก series ถูก resample ลง grid เดือนเดียวกันก่อน (`MonthlyResampler`): เดือนไหนไม่มีข้อมูล → forward-fill จากเดือนก่อน แล้วรายงาน **coverage** ต่อขา (เริ่มมีข้อมูลเมื่อไหร่ / ขาดกี่เดือน) ใส่ใน response เป็น data-quality warning
- ช่วง backtest จริง = ช่วงที่ทุกขามีข้อมูล (intersection) ถ้าผู้ใช้ขอช่วงกว้างกว่านั้น ตัดให้แล้วบอกในผลลัพธ์ ไม่เดาข้อมูลย้อนหลัง

### 4.2 กติกาการจำลอง
- เงินตั้งต้น + DCA รายเดือน ลงทุน **ที่ close ของ bar นั้น** (ไม่มี look-ahead)
- ซื้อได้เศษหน่วย (fractional units) เงินสดคงเหลือติดตามแยก
- Rebalance: `None` / `Monthly` / `Quarterly` / `Yearly` / `Threshold` (เมื่อขาใดเบี่ยงเกิน N% จากเป้า) ทำที่ close ของ bar เดียวกันหลังรับ contribution
- ค่าธรรมเนียม: % ต่อครั้งที่ซื้อ/ขาย (optional) + expense ratio ต่อปีต่อขา (optional, หักรายเดือน)
- F7c: contribution ของแต่ละเดือน = ผลต่างของ `net_invested` จาก `v_cumulative_contributions` (ไม่ใช่ตัวเลข fixed)

### 4.3 ตัวชี้วัด — แสดง **ทั้ง CAGR และ XIRR เสมอ**

| ตัวชี้วัด | นิยาม | หมายเหตุ |
|---|---|---|
| Monthly return (TWR) | `r_t = (V_t − C_t) / V_{t−1} − 1` โดย `C_t` = เงินเข้า(+)/ออก(−) ในเดือน t | ตัด contribution ออกก่อนคำนวณ เพื่อวัด "ฝีมือ strategy" ไม่ใช่ปริมาณเงิน |
| Cumulative TWR | `Π (1 + r_t) − 1` | chain-link |
| **CAGR** | `(1 + TWR_cum)^(12 / n_months) − 1` | time-weighted, ไม่ขึ้นกับจังหวะเติมเงิน — วัด strategy |
| **XIRR** | อัตรา `r` ที่ทำให้ `Σ CF_i / (1 + r)^(d_i / 365) = 0` (รวมมูลค่าปลายทางเป็น CF สุดท้าย) | money-weighted — วัด "เงินของผู้ใช้จริงๆ ได้เท่าไหร่" หา root ด้วย bisection/Newton บน `decimal` ล้วน |
| Volatility (ann.) | `σ(r_t) × √12` | ค่าที่ใส่เข้า/ได้ออกยังเป็น `decimal`, sqrt ของ "อัตรา" (ไม่มีหน่วยเงิน) ภายในใช้ `double` ได้ — ดูหมายเหตุข้อ 8 |
| Sharpe | `(CAGR − r_f) / σ_ann` | `r_f` จาก rate series ที่ผู้ใช้เลือก (default ค่าคงที่) — **เลื่อนไป 2b** เพราะยังไม่มี Rate series ให้เลือกใน 2a |
| Sortino | เหมือน Sharpe แต่ σ เฉพาะเดือนที่ติดลบ | เลื่อนไป 2b ด้วยเหตุผลเดียวกัน |
| Max drawdown | `min_t (V_t / max_{s≤t} V_s − 1)` บน TWR index | รายงานวันที่ peak / trough / เดือนที่ฟื้น (ถ้าฟื้น) |
| Calmar | `CAGR / |MDD|` | |
| Calendar-year returns | chain-link `r_t` รายปี | ตาราง best / worst year |

สถิติความเสี่ยงทั้งหมดคำนวณจาก **TWR series** เท่านั้น — ไม่ให้ปีที่เติมเงินเยอะปลอมเป็นปีที่ผลตอบแทนดี (ตามที่ headm/portfolio-tester และ Portfolio Visualizer ทำ) ตัวอย่างจากแหล่งอ้างอิง: พอร์ต 60/40 + DCA เดือนละ $500 ปี 2006–2026 ได้ CAGR 8.3% แต่ XIRR 9.2% เพราะเงินที่เติมช่วงปี 2008 ซื้อของถูก

### 4.4 ผลลัพธ์ที่ API คืน (`POST /api/backtest/run`)
- equity curve รายเดือน: `date, value, invested, benchmarkValue`
- drawdown series
- metrics table (ทุกตัวในตาราง 4.3) สำหรับ strategy, benchmark และ (ถ้าเลือก) พอร์ตจริง
- calendar-year table
- final allocation (% ต่อขา ณ bar สุดท้าย)
- `warnings[]`: series แบบ price-only, coverage ที่ถูกตัด, เดือนที่ forward-fill, contribution ไม่ครบ (F7c/F7a ก่อนวันที่เริ่ม tag cash flow)

---

## 5. Pitfalls ที่ต้องกันไว้ตั้งแต่ออกแบบ

1. **Price-only vs Total-return** — ดัชนี SET (`^SET.BK` ฯลฯ) จาก Yahoo เป็น price index ไม่รวมปันผล ถ้าใช้เทียบ 10–20 ปี ผลตอบแทนดัชนีจะต่ำกว่าจริงราว 1/3 → `is_total_return = false` สำหรับ series ประเภทดัชนี **แต่สำหรับหุ้นรายตัว Yahoo มีฟิลด์ `adjclose` แยกจาก `close`** ซึ่งปรับปันผล/split แล้ว (dividend-and-split-adjusted) — ใช้ `adjclose` แทน `close` เป็นค่า `close` ที่เก็บใน `price_history` สำหรับ series ประเภทหุ้นรายตัว แล้วตั้ง `is_total_return = true` ได้อย่างถูกต้องกว่าที่ระบุไว้เดิม (ต้องยืนยันพฤติกรรมจริงของ `adjclose` กับ ticker ดัชนีไทยตอน implement — สำหรับดัชนีอาจไม่ต่างจาก `close` เพราะดัชนีไม่มี "ปันผล" ของตัวเอง) → ทุก `price_series` มี flag `is_total_return` และผลลัพธ์ต้องเตือนทุกครั้งที่ขาใดเป็น price-only ให้ผู้ใช้ import SET TRI ผ่าน CSV แทนเมื่อทำได้
2. **Survivorship bias** — กองทุนที่ปิดไป/ควบรวมจะไม่มีใน API ปัจจุบัน backtest ย้อนหลังด้วยกองที่ "ยังอยู่" ให้ภาพดีเกินจริง — บันทึกใน UI ว่า universe คือกองที่ยัง active
3. **NAV lag / วันหยุด** — NAV กองทุนไทยประกาศ T+1 ถึง T+2, ตลาดปิดไม่ตรงกันระหว่างหุ้นไทย / crypto (เทรด 7 วัน) / ทอง → resample เป็นรายเดือนแล้วใช้ "ค่าสุดท้ายที่มี ≤ วันสิ้นเดือน" ตัดปัญหาไปได้เกือบหมด
4. **ทองมี spread** — ราคาซื้อกับราคาขายต่างกันราว 50–100 บาท/บาททอง ใช้ราคารับซื้อคืนเป็นมูลค่า (ตรงกับที่ผู้ใช้กรอกใน positions อยู่แล้ว) และหน่วยเก็บเป็น **บาทต่อกรัม** ให้ตรงกับ `assets.unit = Gram`
5. **Look-ahead** — ห้ามใช้ close ของเดือนถัดไปตัดสินใจ rebalance ของเดือนนี้ engine ทำงานแบบ iterate ไปข้างหน้าเท่านั้น
6. **CSV จากแหล่งไทย** — ปีเป็น พ.ศ., ตัวเลขมี comma, วันที่รูปแบบ `D/M/YYYY` → CSV import ต้องมี preview + column/format mapping เหมือน Excel import wizard ของ F1 (reuse แนวทางเดียวกัน)
7. **Contribution ที่ไม่ครบ** — ข้อมูล import จาก Excel และข้อมูลก่อนเริ่ม tag cash flow ไม่รู้ว่าเดือนไหนเติมเงิน → F7a/F7c ต้องแสดง banner "contribution ไม่ครบก่อนวันที่ X" และเสนอทางเลือกให้ผู้ใช้ backfill Deposit/Withdraw ย้อนหลังผ่านหน้า History
8. **decimal สำหรับเงิน, double อนุญาตเฉพาะขั้นตอนหา "อัตรา"** — cash flow/มูลค่าพอร์ต/drawdown บาทต้องเป็น `decimal` ตลอดสาย ห้ามแปลงเป็น `double` เด็ดขาด แต่ root-finding ของ XIRR, การยกกำลังเศษส่วนของ CAGR, และ sqrt ของ volatility เป็นการคำนวณ "อัตรา/สัดส่วน" ที่ไม่มีหน่วยเงิน — ใช้ `double` ภายในขั้นตอนนั้นได้ (ไม่มี `Math.Pow`/`Math.Sqrt` เวอร์ชัน `decimal` ใน .NET และเขียน Newton เองบน `decimal` มีความเสี่ยงสูงกว่าประโยชน์) ค่าที่ใส่เข้าและค่าที่คืนกลับยังเป็น `decimal` เสมอ

---

## 6. สรุปการตัดสินใจ

| หัวข้อ | ตัดสินใจ |
|---|---|
| ขอบเขต F7 | ครบ 3 แบบ (F7a Performance, F7b Strategy Backtest, F7c Counterfactual) |
| Price store | ตารางใหม่ `price_series` + `price_history` (shared reference data, `owner_user_id` NULL = global) + `assets.price_series_id` + view `v_asset_own_prices` |
| แหล่งราคารอบแรก | CSV import + positions ของผู้ใช้ + Yahoo `.BK` fetcher; SEC NAV / Bitkub / goldtraders เป็น adapter รอบถัดไป |
| Engine | เขียนเอง, `decimal` ล้วน, monthly bar, pure function ใน `Application/Common/Finance/` |
| ตัวชี้วัด | CAGR (TWR) และ XIRR ควบคู่เสมอ + vol / Sharpe / Sortino / MDD / Calmar / calendar-year |
| Cash flow tagging | เพิ่มช่อง "เงินเข้า/ออก (external)" ใน Update Entry → เขียน Deposit/Withdraw txn คู่กับ Adjust ใน `transfer_group_id` เดียวกัน |
| Roadmap | Phase 2 = "Price Data + Backtest" (2a / 2b / 2c) — ดู PRD §8 |
| รอบนี้ | เอกสาร + design เท่านั้น ยังไม่เขียนโค้ด |
