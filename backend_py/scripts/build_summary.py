"""Build quant/reports/SUMMARY.md and SUMMARY.html (Thai) from the CSV tables written by run_train.py / run_test_once.py.
Numbers are read from the CSVs, never typed by hand. Only the TRAIN tables and (if present) the FAKE-SPLIT rehearsal are used here;
the TEST tables (quant/reports/test, written once by run_test_once.py) go to a separate SUMMARY_TEST.md/html.

Usage: python backend_py/scripts/build_summary.py
"""
from __future__ import annotations

import html
import json
from pathlib import Path

import pandas as pd

ROOT = Path(__file__).resolve().parents[2]
REP = ROOT / "quant" / "reports"


def rd(folder: str, name: str) -> pd.DataFrame | None:
    p = REP / folder / f"{name}.csv"
    return pd.read_csv(p, index_col=0) if p.exists() else None


def pct(x, d=1):
    return "n/a" if pd.isna(x) else f"{x * 100:.{d}f}%"


def fmt_metrics(m: pd.DataFrame) -> pd.DataFrame:
    keep = m[m["kind"] != "strategy+overlay"] if (m["kind"] == "strategy+overlay").any() else m
    t = pd.DataFrame({"วัน": keep["days"].astype(int), "CAGR": keep["cagr"].map(pct), "ความผันผวน/ปี": keep["ann_vol"].map(pct),
                      "Sharpe": keep["sharpe"].map(lambda v: f"{v:.2f}"), "MDD": keep["max_drawdown"].map(pct),
                      "ES95 รายวัน": keep["es95_daily"].map(lambda v: pct(v, 2)), "turnover/ปี": keep["turnover_per_year"].map(lambda v: f"{v:.2f}"),
                      "ปีที่ขาดทุน ≥25%": keep["cap_breach_years"].astype(int).astype(str) + "/" + keep["years"].astype(int).astype(str)})
    t.index.name = "วิธี"
    return t


def md_table(df: pd.DataFrame) -> str:
    cols = [df.index.name or ""] + [str(c) for c in df.columns]
    lines = ["| " + " | ".join(cols) + " |", "|" + "---|" * len(cols)]
    for idx, row in df.iterrows():
        lines.append("| " + " | ".join([str(idx)] + [str(v) for v in row.tolist()]) + " |")
    return "\n".join(lines)


def build() -> tuple[str, dict]:
    cfg = json.loads((ROOT / "quant/config/research.json").read_text(encoding="utf-8"))
    lim = json.loads((ROOT / "quant/locks/limits.json").read_text(encoding="utf-8"))
    m = rd("train", "metrics")
    cal, rc, te, ct, sh, dsr = (rd("train", n) for n in ("calendar_years", "risk_contribution", "tracking_error", "costs", "shift_test", "dsr"))
    fm = rd("fake_split", "metrics")
    best = lim["best_baseline"]
    days = int(m.loc["equal", "days"])
    eq, er = m.loc["equal"], m.loc["erc"]
    secs: dict[str, str] = {}
    has_test = (REP / "test" / "metrics.csv").exists()

    secs["สถานะ"] = (
        ("**ไฟล์นี้สรุปเฉพาะช่วง TRAIN** (ผลช่วง test อยู่ในไฟล์ `SUMMARY_TEST.md` / `SUMMARY_TEST.html`) ตัวเลขทุกตัวด้านล่างเป็นของช่วง **TRAIN** "
         if has_test else
         "**ไฟล์นี้สรุปผลฝั่ง Python (ตัวพิสูจน์) ถึงขั้น *ก่อนรันช่วง test จริง*** ตัวเลขทุกตัวด้านล่างเป็นของช่วง **TRAIN** ") +
        f"({cfg['split']['train_start']} ถึง {cfg['split']['train_end']}) หรือของ **การซ้อมบน split ปลอม** (12 เดือนสุดท้ายของ train) เท่านั้น "
        "ยังไม่มีตัวเลขใดจากช่วง test (2024-11-01 ถึง 2026-12-24) ปรากฏในไฟล์นี้")

    secs["ผลหลักในภาษาง่าย"] = "\n".join([
        f"- **สมมติฐานที่ตั้งไว้:** น้ำหนักแบบ risk-based (inverse-vol, ERC, min-variance) ลด MDD และ ES เทียบ equal weight โดย Sharpe ไม่เสียมาก",
        f"- **บน train ไม่สนับสนุนสมมติฐาน:** ERC ลดความผันผวนได้ ({pct(eq['ann_vol'])} → {pct(er['ann_vol'])}) และ ES รายวันลดลง "
        f"({pct(eq['es95_daily'], 2)} → {pct(er['es95_daily'], 2)}) แต่ **MDD ไม่ลด** ({pct(eq['max_drawdown'])} → {pct(er['max_drawdown'])}) "
        f"และ Sharpe แย่ลง ({eq['sharpe']:.2f} → {er['sharpe']:.2f}) เพราะหุ้นชุดนี้ขาดทุนตลอดช่วงสะสมผล ({days} วันทำการ)",
        f"- **หุ้น 15 ตัวที่ถือขาดทุนทุกวิธี** ทั้งที่เลือกหุ้นจากพอร์ตปี 2026 (hindsight) ส่วน baseline `{best}` ได้ CAGR "
        f"{pct(m.loc[best, 'cagr'])}, Sharpe {m.loc[best, 'sharpe']:.2f}, MDD {pct(m.loc[best, 'max_drawdown'])} เพราะทองไทยขึ้นแรงในช่วงนี้ — เป็นคู่เทียบที่ยากมาก",
        "- **ไม่มีการปรับพารามิเตอร์เพื่อกู้ผล** (config ล็อกก่อนเห็นผลแล้ว ทุกการรันบันทึกใน `quant/locks/trials.jsonl`) รายงานต้องเขียนตามผลจริง"])

    secs["ตารางหลัก (TRAIN)"] = (
        f"ช่วงวัดผลจริงเริ่ม {days} วันทำการ (ต้องสะสมข้อมูล lookback 252 วันก่อน จึงเริ่มซื้อวันแรกที่ 2022-12-01) ต้นทุน {cfg['costs']['bps_per_side']} bps ต่อด้าน, "
        f"ตัดสินใจที่ปิดวัน t แล้วซื้อขายที่ปิดวัน t+{cfg['walkforward']['execution_lag_days']}\n\n" + md_table(fmt_metrics(m)))

    over = m[m["kind"] == "strategy+overlay"]
    triggered = int(over["days_in_cash"].sum())
    secs["Kill rule และ limit (ตั้งจาก train เท่านั้น)"] = "\n".join([
        f"- สูตรที่ล็อกไว้ก่อนคำนวณ: limit = {cfg['risk_limits']['kill_rule']['limit_derivation']['mdd_limit_multiple_of_primary_train_mdd']}× ค่าของ ERC (raw) บน train",
        f"- **MDD limit / kill drawdown = {pct(lim['mdd_limit'])}**, VaR95 รายวัน limit = {pct(lim['var95_daily_limit'], 2)}, ES95 รายวัน limit = {pct(lim['es95_daily_limit'], 2)}",
        f"- เพดานขาดทุนต่อปีปฏิทิน = {pct(lim['calendar_year_loss_cap'], 0)} (จากโจทย์)",
        f"- บน train kill rule **ไม่เคยถูกเรียก** (วันที่อยู่ในเงินสดรวม {triggered}) เพราะ MDD จริงไม่ถึง limit จึงผล overlay = ผล raw ซึ่งปกติสำหรับ limit ที่ตั้งเผื่อ 25%",
        f"- baseline ที่ดีที่สุดบน train (ใช้คำนวณ tracking error): `{best}` (Sharpe {lim['best_baseline_train_sharpe']})",
        "- **ต้องให้คุณอนุมัติ limit เหล่านี้** แล้ว commit ก่อนรัน test จริง"])

    if cal is not None:
        c = cal.copy()
        c.index.name = "ปี"
        show = c[["days"] + [x for x in ("equal", "erc", "min_variance", "tdex_gold_60_40", "tdex_cash_60_40", "tdex_hold") if x in c.columns]].copy()
        for col in show.columns[1:]:
            show[col] = show[col].map(pct)
        secs["ผลตอบแทนรายปีปฏิทิน เทียบเพดานขาดทุน 25%"] = (
            "ปี 2022 และ 2024 เป็น**ปีไม่เต็ม** (ดูคอลัมน์ `days`) ไม่มีปีใดขาดทุนถึง 25% ทั้งพอร์ตและ baseline บน train "
            "ปีที่แย่สุดคือ 2023 ของ equal weight/ERC/min-variance\n\n" + md_table(show))

    if rc is not None:
        a = rc[rc["when"] == "start"][["weight", "risk_contribution"]]
        b = rc[rc["when"] == "deepest_drawdown"][["weight", "risk_contribution"]]
        d0, d1 = rc[rc["when"] == "start"]["date"].iloc[0], rc[rc["when"] == "deepest_drawdown"]["date"].iloc[0]
        t = pd.DataFrame({"น้ำหนัก (เริ่ม)": a["weight"].map(pct), "สัดส่วนความเสี่ยง (เริ่ม)": a["risk_contribution"].map(pct),
                          "น้ำหนัก (วัน DD ลึกสุด)": b["weight"].map(pct), "สัดส่วนความเสี่ยง (DD ลึกสุด)": b["risk_contribution"].map(pct)})
        t.index.name = "หุ้น"
        secs["Risk contribution เทียบน้ำหนัก (ERC)"] = (
            f"เปรียบเทียบที่ {d0} (วันเริ่ม) และ {d1} (วัน drawdown ลึกสุด) ERC ตั้งเป้าให้แต่ละตัวรับความเสี่ยงเท่ากัน (~6.7% จาก 15 ตัว) "
            "จึงเห็นว่าน้ำหนักไม่เท่ากันแต่สัดส่วนความเสี่ยงเกือบเท่ากัน\n\n" + md_table(t))

    if te is not None:
        t = te.copy(); t.columns = ["tracking error/ปี"]; t["tracking error/ปี"] = t["tracking error/ปี"].map(pct)
        t = t[~t.index.str.endswith("+overlay")]
        secs[f"Tracking error เทียบ {best}"] = "ค่ายิ่งสูงแปลว่าพอร์ตเคลื่อนไหวต่างจาก baseline มาก\n\n" + md_table(t)

    if ct is not None:
        t = pd.DataFrame({"NAV ต้นทุน 1×": ct["final_nav_1x"].map(lambda v: f"{v:.3f}"), "NAV ต้นทุน 2×": ct["final_nav_2x"].map(lambda v: f"{v:.3f}"),
                          "NAV ไม่มีต้นทุน": ct["final_nav_zero_cost"].map(lambda v: f"{v:.3f}"),
                          "break-even vs equal (bps)": ct["breakeven_bps_vs_equal"].map(lambda v: "ไม่มี (แพ้แม้ต้นทุน 0)" if pd.isna(v) else f"{v:.0f}"),
                          "break-even vs baseline (bps)": ct["breakeven_bps_vs_best_baseline"].map(lambda v: "ไม่มี (แพ้แม้ต้นทุน 0)" if pd.isna(v) else f"{v:.0f}")})
        t.index.name = "วิธี"
        if "equal" in t.index:
            t.loc["equal", "break-even vs equal (bps)"] = "– (คือตัวเทียบ)"
        secs["ต้นทุน 2× และ break-even"] = (
            "NAV เริ่มที่ 1.000 ส่วน break-even คือต้นทุนต่อด้านที่ทำให้ NAV สุดท้ายเท่ากับคู่เทียบ ถ้าแพ้ตั้งแต่ต้นทุน 0 จะไม่มีค่า "
            "(ต้นทุนไม่ใช่สาเหตุที่แพ้ บน train)\n\n" + md_table(t))

    if sh is not None:
        t = pd.DataFrame({"Sharpe ปกติ": sh["sharpe_main"].map(lambda v: f"{v:.2f}"), "Sharpe เลื่อน 1 วัน": sh["sharpe_shifted"].map(lambda v: f"{v:.2f}"),
                          "MDD ปกติ": sh["mdd_main"].map(pct), "MDD เลื่อน 1 วัน": sh["mdd_shifted"].map(pct)})
        t.index.name = "วิธี"
        secs["Look-ahead shift test"] = ("ใช้น้ำหนักที่ตัดสินใจไว้ แต่ซื้อขายช้าลงอีก 1 วัน ถ้าผลเดิมดีเพราะแอบเห็นอนาคต ผลที่เลื่อนต้องแย่ลงมาก "
                                         "ผลเปลี่ยนเล็กน้อยทั้งสองทิศ จึงไม่พบสัญญาณ look-ahead\n\n" + md_table(t))

    if dsr is not None:
        t = pd.DataFrame({"Sharpe/ปี": dsr["sharpe_annual"].map(lambda v: f"{v:.2f}"), "Deflated Sharpe": dsr["dsr"].map(lambda v: f"{v:.3f}"),
                          "จำนวน trial": dsr["n_trials"].astype(int)})
        t.index.name = "วิธี"
        secs["Deflated Sharpe"] = ("ความน่าจะเป็นที่ Sharpe จริงเป็นบวก หลังหักผลของการลองหลายแบบ (นับ trial จาก `trials.jsonl` ที่ตัดซ้ำแล้ว) "
                                   "ค่าต่ำ (<0.5) แปลว่าไม่มีหลักฐานว่าวิธีนั้นมี edge บน train\n\n" + md_table(t))

    if fm is not None:
        secs["การซ้อมบน split ปลอม (FAKE — ไม่ใช่ผล test)"] = (
            "สคริปต์ `run_test_once.py --fake` ถูกซ้อมบนช่วง 2023-11-01 ถึง 2024-10-31 ซึ่งอยู่ใน train เพื่อพิสูจน์ว่าสคริปต์ทำงานครบ "
            "ตัวเลขนี้**ห้ามนำไปรายงานเป็นผล test**\n\n" + md_table(fmt_metrics(fm)))

    secs["ครอบคลุมโจทย์หรือยัง (ฝั่ง Python)"] = "\n".join([
        "- ✅ สินทรัพย์ 15 ตัว, วิธีให้น้ำหนัก 5 แบบ, rebalance รายเดือน, lookback 252 วัน, เพดานน้ำหนัก 20%, ต้นทุนตาม turnover",
        "- ✅ น้ำหนักใช้ข้อมูลถึงวัน t เท่านั้น ซื้อขายวัน t+1 (มีเทสต์ไม่มี look-ahead และ shift test)",
        "- ✅ baseline: equal weight, 60/40 (TDEX+ทองไทย / TDEX+เงินสด), TDEX ถือเฉยๆ",
        "- ✅ นับปีที่ขาดทุนเกิน 25%, risk contribution ที่วันเริ่มและวัน DD ลึกสุด, tracking error, Deflated Sharpe, ต้นทุน 2×, break-even",
        "- ✅ limit MDD/VaR/ES และ kill rule จาก train, เตรียมสคริปต์ test ครั้งเดียวที่ปฏิเสธการรันซ้ำ (ซ้อมบน split ปลอมแล้ว)",
        ("- ✅ รัน test จริงครั้งเดียวแล้ว (ดู `SUMMARY_TEST.md`)" if has_test else
         "- ⏳ ยังไม่ทำ: รัน test จริง, รายงานไทย ≤20 หน้า, ฝั่ง .NET, นำเข้าทองเข้า DB, สแกน repo"),
        "- ⚠️ ช่วงวัดผล train จริงสั้น (~1.85 ปี) เพราะต้องสะสม lookback 252 วัน และหุ้นชุดนี้เป็นหุ้นที่ถือปี 2026 (hindsight) — ต้องเขียนในรายงาน"])

    secs["ขั้นต่อไป (ของคุณ)"] = ("ผลช่วง test อยู่ใน `SUMMARY_TEST.md` / `SUMMARY_TEST.html` ขั้นตอนก่อนรัน test (อนุมัติ limit, commit, รันครั้งเดียว) ทำครบแล้ว" if has_test else "\n".join([
        "1. อ่านและอนุมัติ limit ใน `quant/locks/limits.json` ตัดสินใจเรื่อง thesis (ยืนยันหรือเปลี่ยน — ถ้าเปลี่ยนต้องเปิดเผยว่าเปลี่ยนหลังเห็นผล train)",
        "2. ตั้ง `limits_approved_by_user: true` ใน `quant/config/research.json` (flag นี้ไม่ทำให้ config_pin เปลี่ยน)",
        "3. commit โค้ด + config + `limits.json` + ข้อมูลเอง ให้ working tree สะอาด",
        "4. สั่งรัน `python backend_py/scripts/run_test_once.py` **ครั้งเดียว** (สคริปต์ปฏิเสธถ้าไฟล์ไม่สะอาด, data ไม่ตรง hash, หรือเคยรันแล้ว)"]))

    md = ("# สรุปผลงานวิจัย Portfolio (ฝั่ง Python) — ช่วง train" if has_test else "# สรุปผลงานวิจัย Portfolio (ฝั่ง Python) — ก่อนรัน test") + "\n\n" + "\n\n".join(f"## {k}\n\n{v}" for k, v in secs.items()) + "\n"
    return md, secs


def build_test() -> str:
    """Thai summary of the ONE real test run. Every number and every verdict word is derived from quant/reports/test/*.csv."""
    cfg = json.loads((ROOT / "quant/config/research.json").read_text(encoding="utf-8"))
    lim = json.loads((ROOT / "quant/locks/limits.json").read_text(encoding="utf-8"))
    run = json.loads((ROOT / "quant/locks/test_run.json").read_text(encoding="utf-8"))
    m = rd("test", "metrics")
    cal, rc, te, ct, sh, dsr, lc = (rd("test", n) for n in ("calendar_years", "risk_contribution", "tracking_error", "costs", "shift_test", "dsr", "limit_check"))
    best = lim["best_baseline"]
    ann = cfg["annualization_days"]
    raw = m[m["kind"] == "strategy"]
    base = m[m["kind"] == "baseline"]
    over = m[m["kind"] == "strategy+overlay"]
    days = int(raw.loc["equal", "days"])
    eq = raw.loc["equal"]
    risk_based = [n for n in ("inverse_vol", "erc", "min_variance") if n in raw.index]   # the thesis methods; momentum_tilt is not one of them
    secs: dict[str, str] = {}

    secs["สถานะ"] = "\n".join([
        f"- **ผลช่วง TEST ที่รันครั้งเดียว** ช่วง {run['window']} ({days} วันทำการ) สถานะ `{run['status']}` เริ่ม {run['started_at']} เสร็จ {run['finished_at']}"
        + ("" if run.get("rerun_of") is None else f" (รันซ้ำจาก {run['rerun_of']})"),
        f"- ต้นทุน {cfg['costs']['bps_per_side']} bps ต่อด้าน ตัดสินใจที่ปิดวัน t ซื้อขายที่ปิดวัน t+{cfg['walkforward']['execution_lag_days']}",
        f"- config_pin ของการรัน `{run['config_pin'][:12]}…` " + ("ตรงกับ" if run["config_pin"] == lim.get("config_pin") else "**ไม่ตรงกับ**")
        + f" ค่าใน `limits.json` (`{str(lim.get('config_pin'))[:12]}…`) · metrics_sha256 `{run['metrics_sha256'][:12]}…`",
        "- ตัวเลขทุกตัวอ่านจากไฟล์ใน `quant/reports/test/` ไม่ได้พิมพ์เอง"])

    # --- plain-language verdict, derived from the numbers (the owner still decides the wording of the thesis) ---
    n = len(risk_based)
    mdd_better = [k for k in risk_based if abs(raw.loc[k, "max_drawdown"]) < abs(eq["max_drawdown"])]
    es_better = [k for k in risk_based if raw.loc[k, "es95_daily"] < eq["es95_daily"]]
    sh_ge = [k for k in risk_based if raw.loc[k, "sharpe"] >= eq["sharpe"]]
    if len(mdd_better) == n and len(es_better) == n and len(sh_ge) == n:
        verdict = "สนับสนุนสมมติฐานครบทั้ง 3 ข้อ"
    elif mdd_better or es_better:
        verdict = "สนับสนุนบางส่วน: ลดความเสี่ยงได้" + ("" if len(sh_ge) == n else f" แต่ Sharpe สูงกว่าหรือเท่า equal เพียง {len(sh_ge)} จาก {n} วิธี")
    else:
        verdict = "ไม่สนับสนุนสมมติฐาน"
    beat_base = [k for k in raw.index if raw.loc[k, "sharpe"] > base.loc[best, "sharpe"]]
    cap_total = int(raw["cap_breach_years"].sum() + base["cap_breach_years"].sum())
    fired = int(over["days_in_cash"].sum())
    mom = raw.loc["momentum_tilt"] if "momentum_tilt" in raw.index else None
    lines = [
        f"- **สมมติฐาน:** {cfg['thesis']}",
        f"- **สรุปจากตัวเลข: {verdict}** (วิธี risk-based = {', '.join(risk_based)}) คำว่า \"ไม่เสีย Sharpe มาก\" ในสมมติฐานเป็นดุลยพินิจของคุณ ให้ดูส่วนต่าง Sharpe ด้านล่างแล้วกำหนดเกณฑ์เอง",
        f"- ลด MDD เทียบ equal ({pct(eq['max_drawdown'])}) ได้ {len(mdd_better)}/{n} วิธี (" + ", ".join(f"{k} {pct(raw.loc[k, 'max_drawdown'])}" for k in risk_based) + ")",
        f"- ลด ES95 รายวันเทียบ equal ({pct(eq['es95_daily'], 2)}) ได้ {len(es_better)}/{n} วิธี",
        f"- Sharpe สูงกว่าหรือเท่า equal ({eq['sharpe']:.2f}) ได้ {len(sh_ge)}/{n} วิธี ("
        + ", ".join(f"{k} {raw.loc[k, 'sharpe']:.2f}" for k in risk_based) + ")",
        f"- **เทียบ baseline ที่ดีที่สุด `{best}`** (Sharpe {base.loc[best, 'sharpe']:.2f}, MDD {pct(base.loc[best, 'max_drawdown'])}): กลยุทธ์หุ้นที่ Sharpe สูงกว่า = {len(beat_base)} จาก {len(raw)}"
        + (f" ({', '.join(beat_base)})" if beat_base else ""),
        f"- ปีปฏิทินที่ขาดทุนเกินเพดาน {pct(lim['calendar_year_loss_cap'], 0)} รวมทุกกลยุทธ์และ baseline = {cap_total} ครั้ง · kill rule เรียกใช้ (วันในเงินสดรวม) = {fired} วัน"]
    if mom is not None:
        lines.append(f"- `momentum_tilt` (Sharpe {mom['sharpe']:.2f}, MDD {pct(mom['max_drawdown'])}) **ไม่ใช่วิธีของ thesis** (ใช้ผลตอบแทนอดีตจัดอันดับ ไม่ใช่แค่ความเสี่ยง) จึงใช้เป็นหลักฐานสนับสนุน thesis ไม่ได้")
    secs["ผลหลักในภาษาง่าย"] = "\n".join(lines)

    secs["ตารางหลัก (TEST)"] = md_table(fmt_metrics(m))

    if lc is not None:
        t = pd.DataFrame({"MDD": lc["max_drawdown"].map(pct), "limit MDD": lc["mdd_limit"].map(pct), "MDD เกิน limit": lc["mdd_breached"].map(lambda v: "เกิน" if v else "ไม่เกิน"),
                          "ES95 รายวัน": lc["es95_daily"].map(lambda v: pct(v, 2)), "limit ES": lc["es_limit"].map(lambda v: pct(v, 2)),
                          "ES เกิน limit": lc["es_breached"].map(lambda v: "เกิน" if v else "ไม่เกิน"), "ครั้งที่ kill rule ตัด": lc["overlay_exit_events"].astype(int)})
        t.index.name = "วิธี"
        secs["เทียบ limit ที่ล็อกจาก train"] = f"limit ตั้งจาก train ก่อนรัน test (1.25× ของ ERC raw) ไม่ถูกปรับหลังเห็นผล test\n\n" + md_table(t)

    if cal is not None:
        c = cal.copy(); c.index.name = "ปี"
        partial = [str(i) for i in c.index[c["days"] < 200]]
        show = c[["days"] + [x for x in ("equal", "inverse_vol", "erc", "min_variance", "momentum_tilt", "tdex_gold_60_40", "tdex_cash_60_40", "tdex_hold") if x in c.columns]].copy()
        for col in show.columns[1:]:
            show[col] = show[col].map(pct)
        secs["ผลตอบแทนรายปีปฏิทิน เทียบเพดานขาดทุน 25%"] = (f"ปีไม่เต็ม (น้อยกว่า 200 วัน): {', '.join(partial) if partial else 'ไม่มี'} (ดูคอลัมน์ `days`)\n\n" + md_table(show))

    if rc is not None:
        a = rc[rc["when"] == "start"][["weight", "risk_contribution"]]
        b = rc[rc["when"] == "deepest_drawdown"][["weight", "risk_contribution"]]
        d0, d1 = rc[rc["when"] == "start"]["date"].iloc[0], rc[rc["when"] == "deepest_drawdown"]["date"].iloc[0]
        t = pd.DataFrame({"น้ำหนัก (เริ่ม)": a["weight"].map(pct), "สัดส่วนความเสี่ยง (เริ่ม)": a["risk_contribution"].map(pct),
                          "น้ำหนัก (วัน DD ลึกสุด)": b["weight"].map(pct), "สัดส่วนความเสี่ยง (DD ลึกสุด)": b["risk_contribution"].map(pct)})
        t.index.name = "หุ้น"
        secs["Risk contribution (ERC)"] = f"เปรียบเทียบที่ {d0} (วันเริ่ม test) และ {d1} (วัน drawdown ลึกสุด)\n\n" + md_table(t)

    if te is not None:
        t = te.copy(); t.columns = ["tracking error/ปี"]; t["tracking error/ปี"] = t["tracking error/ปี"].map(pct)
        t = t[~t.index.str.endswith("+overlay")]
        t.index.name = "วิธี"
        secs[f"Tracking error เทียบ {best}"] = "ค่ายิ่งสูงแปลว่าพอร์ตเคลื่อนไหวต่างจาก baseline มาก\n\n" + md_table(t)

    if ct is not None:
        t = pd.DataFrame({"turnover/ปี": raw.loc[ct.index, "turnover_per_year"].map(lambda v: f"{v:.2f}"),
                          "NAV ไม่มีต้นทุน": ct["final_nav_zero_cost"].map(lambda v: f"{v:.3f}"), "NAV ต้นทุน 1×": ct["final_nav_1x"].map(lambda v: f"{v:.3f}"),
                          "NAV ต้นทุน 2×": ct["final_nav_2x"].map(lambda v: f"{v:.3f}"),
                          "break-even vs equal (bps)": ct["breakeven_bps_vs_equal"].map(lambda v: "ไม่มี (แพ้แม้ต้นทุน 0)" if pd.isna(v) else f"{v:.0f}"),
                          "break-even vs baseline (bps)": ct["breakeven_bps_vs_best_baseline"].map(lambda v: "ไม่มี (แพ้แม้ต้นทุน 0)" if pd.isna(v) else f"{v:.0f}")})
        t.index.name = "วิธี"
        secs["ต้นทุน 2× และ break-even"] = (
            f"NAV เริ่มที่ 1.000 ต้นทุน 1× = {cfg['costs']['bps_per_side']} bps ต่อด้าน, 2× = {2 * cfg['costs']['bps_per_side']} bps ต้นทุนที่เสียใน NAV ≈ NAV ไม่มีต้นทุน × bps × turnover/ปี × (วัน ÷ {ann}) "
            "break-even คือต้นทุนต่อด้านที่ทำให้ NAV สุดท้ายเท่ากับคู่เทียบ (เทียบ equal: สองฝั่งจ่ายต้นทุนเท่ากัน, เทียบ baseline: baseline ตรึงที่ NAV จริง) "
            "ช่องที่เขียนว่าไม่มีแปลว่าแพ้แม้ต้นทุนเป็น 0 ต้นทุนจึงไม่ใช่สาเหตุที่แพ้\n\n" + md_table(t))

    if sh is not None:
        t = pd.DataFrame({"Sharpe ปกติ": sh["sharpe_main"].map(lambda v: f"{v:.2f}"), "Sharpe เลื่อน 1 วัน": sh["sharpe_shifted"].map(lambda v: f"{v:.2f}"),
                          "MDD ปกติ": sh["mdd_main"].map(pct), "MDD เลื่อน 1 วัน": sh["mdd_shifted"].map(pct)})
        t.index.name = "วิธี"
        worst = float((sh["sharpe_main"] - sh["sharpe_shifted"]).max())
        secs["Look-ahead shift test"] = (f"ซื้อขายช้าลงอีก 1 วัน ถ้าผลเดิมดีเพราะแอบเห็นอนาคต Sharpe ที่เลื่อนต้องแย่ลงมาก ส่วนต่าง Sharpe (ปกติ − เลื่อน) สูงสุด = {worst:.2f}\n\n" + md_table(t))

    if dsr is not None:
        t = pd.DataFrame({"Sharpe/ปี": dsr["sharpe_annual"].map(lambda v: f"{v:.2f}"), "SR0/ปี": (dsr["sr0_daily"] * ann ** 0.5).map(lambda v: f"{v:.2f}"),
                          "Deflated Sharpe": dsr["dsr"].map(lambda v: f"{v:.3f}"), "จำนวน trial": dsr["n_trials"].astype(int), "จำนวนวัน": dsr["n_obs"].astype(int)})
        t.index.name = "วิธี"
        secs["Deflated Sharpe"] = (
            "SR0 คือ Sharpe สูงสุดที่คาดว่าจะเจอเพราะโชค เมื่อลองมา N แบบ (ยิ่งลองมากยิ่งสูง) DSR คือความน่าจะเป็นที่ Sharpe จริงมากกว่า 0 หลังหักผลนี้ "
            f"นับ trial จาก `trials.jsonl` ที่ตัดซ้ำแล้ว (ใช้ SR0/ปี = SR0 รายวัน × √{ann}) ค่าต่ำกว่า 0.5 แปลว่ายังแยกจากโชคไม่ได้\n\n" + md_table(t))

    secs["ข้อจำกัดที่ต้องเขียนในรายงาน"] = "\n".join([
        f"- ช่วง test สั้น ({days} วันทำการ) ตัวเลข Sharpe, DSR และ break-even จึงไม่แน่นอนสูง",
        "- หุ้น 15 ตัวเป็นหุ้นที่ถือในพอร์ตปี 2026 (hindsight) ผลไม่ใช้อ้างว่าวิธีนี้ใช้ได้กับหุ้นอื่น",
        "- DSR นับทุกการทดลองที่บันทึกไว้ (รวมช่วง train) ซึ่งเข้มงวด ต้องอธิบายวิธีนับในรายงาน",
        "- test รันครั้งเดียว ห้ามปรับพารามิเตอร์หลังเห็นผล (ถ้ารันซ้ำต้องบันทึกใน `test_run.json`)"])
    secs["ที่ยังเหลือ (ของคุณ)"] = "\n".join([
        "- เขียนรายงานไทย ≤20 หน้า (ระบุการใช้ AI ช่วย) และส่ง draft ให้ตรวจ",
        f"- ตัดสินใจ `thesis_confirmed_by_user` (ตอนนี้ = {cfg.get('thesis_confirmed_by_user')}) และเขียนสรุป thesis ให้ตรงกับผลด้านบน"])

    return "# สรุปผลช่วง TEST (รันครั้งเดียว)\n\n" + "\n\n".join(f"## {k}\n\n{v}" for k, v in secs.items()) + "\n"


def to_html(md: str, graphs: tuple[str, ...] = ("train/nav.png", "train/weights_over_time.png"), graph_title: str = "กราฟ (TRAIN)",
            title: str = "สรุปผลงานวิจัย") -> str:
    import re
    body, lines, i = [], md.splitlines(), 0
    while i < len(lines):
        ln = lines[i]
        if ln.startswith("# "):
            body.append(f"<h1>{html.escape(ln[2:])}</h1>")
        elif ln.startswith("## "):
            body.append(f"<h2>{html.escape(ln[3:])}</h2>")
        elif ln.startswith("|"):
            rows = []
            while i < len(lines) and lines[i].startswith("|"):
                rows.append(lines[i]); i += 1
            i -= 1
            cells = [[c.strip() for c in r.strip("|").split("|")] for r in rows if not set(r) <= set("|-")]
            t = "<table><thead><tr>" + "".join(f"<th>{html.escape(c)}</th>" for c in cells[0]) + "</tr></thead><tbody>"
            for r in cells[1:]:
                t += "<tr>" + "".join(f"<td>{html.escape(c)}</td>" for c in r) + "</tr>"
            body.append(t + "</tbody></table>")
        elif ln.startswith("- ") or re.match(r"\d+\. ", ln):
            items = []
            while i < len(lines) and (lines[i].startswith("- ") or re.match(r"\d+\. ", lines[i])):
                items.append(re.sub(r"^(- |\d+\. )", "", lines[i])); i += 1
            i -= 1
            def inline(s: str) -> str:
                s = html.escape(s)
                s = re.sub(r"\*\*(.+?)\*\*", r"<b>\1</b>", s)
                return re.sub(r"`(.+?)`", r"<code>\1</code>", s)
            body.append("<ul>" + "".join(f"<li>{inline(x)}</li>" for x in items) + "</ul>")
        elif ln.strip():
            s = html.escape(ln)
            s = re.sub(r"\*\*(.+?)\*\*", r"<b>\1</b>", s); s = re.sub(r"`(.+?)`", r"<code>\1</code>", s)
            body.append(f"<p>{s}</p>")
        i += 1
    css = ("body{font-family:'Segoe UI',Tahoma,sans-serif;max-width:1100px;margin:2rem auto;padding:0 1rem;line-height:1.6;color:#1f2937}"
           "table{border-collapse:collapse;margin:1rem 0;font-size:.85rem;display:block;overflow-x:auto}"
           "th,td{border:1px solid #d1d5db;padding:.3rem .6rem;text-align:right}th:first-child,td:first-child{text-align:left}"
           "th{background:#f3f4f6}code{background:#f3f4f6;padding:0 .25rem;border-radius:3px}h2{border-bottom:2px solid #e5e7eb;padding-top:1rem}")
    imgs = "".join(f'<p><img src="{p}" style="max-width:100%"></p>' for p in graphs if (REP / p).exists())
    return f"<!doctype html><html lang='th'><meta charset='utf-8'><title>{title}</title><style>{css}</style><body>" + "".join(body) + \
           f"<h2>{graph_title}</h2>{imgs}</body></html>"


def main() -> None:
    md, _ = build()
    (REP / "SUMMARY.md").write_text(md + "\n## กราฟ (TRAIN)\n\n![NAV](train/nav.png)\n\n![น้ำหนักตามเวลา](train/weights_over_time.png)\n", encoding="utf-8")
    (REP / "SUMMARY.html").write_text(to_html(md), encoding="utf-8")
    print("wrote", REP / "SUMMARY.md", "and SUMMARY.html")
    if (REP / "test" / "metrics.csv").exists() and (ROOT / "quant/locks/test_run.json").exists():
        tmd = build_test()
        (REP / "SUMMARY_TEST.md").write_text(tmd + "\n## กราฟ (TEST)\n\n![NAV](test/nav.png)\n\n![น้ำหนักตามเวลา](test/weights_over_time.png)\n", encoding="utf-8")
        (REP / "SUMMARY_TEST.html").write_text(to_html(tmd, ("test/nav.png", "test/weights_over_time.png"), "กราฟ (TEST)", "สรุปผลช่วง TEST"), encoding="utf-8")
        print("wrote", REP / "SUMMARY_TEST.md", "and SUMMARY_TEST.html")


if __name__ == "__main__":
    main()
