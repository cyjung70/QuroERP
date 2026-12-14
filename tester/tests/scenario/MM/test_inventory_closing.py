"""MM inventory month closing: closed months block movements, month-end negative stock per mode, cost adjustments.

Scenarios MM-TS-007, MM-TS-008 and MM-TS-018 (tester/docs/scenarios/MM/). Dates are counted from the company today:
M-1/10 is the 10th of last month. The inventory_closing fixture checks that no month is closed at the start, closes the
months before last month first (close_until), and cancels every closed month after the test. The expected values are
the scenarios' values; the month total average formula is not computed here (tester/AGENTS.md §5.3). No country marker:
tax code NONE and whole prices give the same results on a US and a KR test DB.
"""

from __future__ import annotations

import datetime as dt
import re
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.data import (
    DEFAULT_WAREHOUSE,
    calculate_closing,
    cancel_closing,
    close_inventory,
    create_direct_shipment,
    create_goods_receipt,
    create_stock_item,
    db_year_month,
    dec,
    expect,
    expect_problem,
    get_cost_adjustment,
    get_item,
    last_month_day,
    put_cost_adjustment_line,
    put_inventory_setting,
    receipt_line,
    year_month,
)

# MM-TS-007 inputs and expected values
TS007_G1 = (10, 10, 5)  # (day of M-1, qty, price)
TS007_H1 = (20, 4, 20)
TS007_G2_QTY, TS007_G2_PRC = 5, 5
TS007_LATE_DAY, TS007_LATE_QTY, TS007_LATE_RCPT_PRC, TS007_LATE_SHIP_PRC = 25, 1, 5, 20
TS007_MONTH_ROW = {"bas_qty": 0, "rcpt_qty": 10, "issue_qty": 4, "bal_qty": 6, "bal_amt": 30}

# MM-TS-008 inputs
TS008_G1 = (5, 2, 5)
TS008_SHIP = (10, 5, 20)
TS008_G2 = (12, 3, 5)
TS008_CLEANUP_DAY = 20

# MM-TS-008 expected results per mode (scenario table "기대 결과")
TS008_BY_MODE = [
    pytest.param("ALLOW_IN_MONTH", "MM-E-010", 0, id="ALLOW_IN_MONTH"),
    pytest.param("DENY", "MM-E-001", 5, id="DENY"),
]
TS008_MONTH_END = Decimal(-3)
TS008_ONHAND_AT_STEP1 = Decimal(2)

# MM-TS-018 inputs
TS018_RECEIPTS = [(2, 10, 10), (8, 10, 16)]
TS018_SHIPMENTS = [(5, 5, 20), (20, 5, 20)]
TS018_G3 = (25, 1, 34)
TS018_FIRST_EDIT = 4
TS018_SECOND_EDIT = 15
TS018_EDIT_AFTER_CONFIRM = 20

# MM-TS-018 expected values (scenario table "기대 결과")
TS018_A1_LINE = {
    "issueQty": 10,
    "movingAvgAmt": 120,
    "periodAvgPrc": 13,
    "periodAvgAmt": 130,
    "calcAdjustAmt": 10,
    "adjustAmt": 10,
    "endingQty": 10,
}
TS018_A2_LINE = {"periodAvgPrc": 14, "periodAvgAmt": 140, "calcAdjustAmt": 20, "adjustAmt": 20, "endingQty": 11}
TS018_ISSUE_PERIOD_AVG_AMT = Decimal(-70)
TS018_MONTH_ROW = {"bal_qty": 11, "bal_amt": 159}


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any] | None:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchone()


def _close_year_month(db: psycopg.Connection, company_code: str) -> str | None:
    row = _one(db, "SELECT close_year_month FROM bc_company WHERE company_code = %s", company_code)
    assert row is not None, f"Company {company_code} is not in the test DB"
    return row["close_year_month"]


def _month_row(db: psycopg.Connection, item_id: int, warehouse: int, day: dt.date) -> dict[str, Any] | None:
    return _one(
        db,
        "SELECT bas_qty, rcpt_qty, issue_qty, bal_qty, bal_amt FROM mm_monthly_inventory"
        " WHERE item_id = %s AND warehouse_id = %s AND year_month = %s",
        item_id,
        warehouse,
        db_year_month(day),
    )


def _month_rows(db: psycopg.Connection, item_id: int, day: dt.date) -> int:
    return _count(
        db,
        "SELECT count(*) FROM mm_monthly_inventory WHERE item_id = %s AND year_month = %s",
        item_id,
        db_year_month(day),
    )


def _moves_on(db: psycopg.Connection, item_id: int, day: dt.date) -> int:
    return _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s AND document_dt = %s", item_id, day)


def _issues(db: psycopg.Connection, item_id: int) -> list[dict[str, Any]]:
    """The item's sales issue (DN) movements."""
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(
            "SELECT qty, negative_stock, period_avg_amt FROM mm_goods_movement"
            " WHERE item_id = %s AND mov_type = 'DN' ORDER BY id",
            (item_id,),
        )
        return cur.fetchall()


def _shipments(db: psycopg.Connection, customer_id: int) -> int:
    return _count(db, "SELECT count(*) FROM sd_shipment WHERE customer_id = %s", customer_id)


def _invoices(db: psycopg.Connection, customer_id: int) -> int:
    return _count(db, "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s", customer_id)


def _line_of(document: dict[str, Any], item_id: int) -> dict[str, Any]:
    lines = [line for line in document["lines"] if line["itemId"] == item_id]
    assert len(lines) == 1, f"Cost adjustment {document['adjustNo']} has {len(lines)} lines of item {item_id}"
    return lines[0]


def _assert_line(line: dict[str, Any], expected: dict[str, int]) -> None:
    for name, value in expected.items():
        assert dec(line[name]) == value, f"{name}: {line[name]} != {value}"


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("MM-TS-007")
@pytest.mark.br("MM-BR-004")
@pytest.mark.br("MM-BR-006")
@pytest.mark.br("MM-BR-401")
@pytest.mark.br("MM-BR-402")
@pytest.mark.br("MM-BR-403")
@pytest.mark.br("MM-BR-406")
@pytest.mark.br("SD-BR-111")
@pytest.mark.parametrize("negative_stock_mode", ["DENY"], indirect=True)
def test_closed_month_blocks_movements_until_the_closing_is_cancelled(
    api, db, settings, error_lang, negative_stock_mode, inventory_closing, mm, vendor, stock_item, customer
):
    item_id = stock_item["id"]
    main = mm.main_warehouse_id
    last_month = last_month_day(mm.today, 1)
    month_before = last_month_day(last_month, 1)
    late_day = last_month_day(mm.today, TS007_LATE_DAY)

    # Prerequisite data: G1 and H1 last month, G2 today
    day, qty, prc = TS007_G1
    g1_dt = last_month_day(mm.today, day)
    expect(create_goods_receipt(api, vendor["id"], g1_dt, main, [receipt_line(item_id, qty, prc, main)]), 201)
    day, qty, prc = TS007_H1
    h1_dt = last_month_day(mm.today, day)
    expect(create_direct_shipment(api, customer["id"], h1_dt, main, item_id, qty, prc, mm.no_tax_id), 201)
    g2 = [receipt_line(item_id, TS007_G2_QTY, TS007_G2_PRC, main)]
    expect(create_goods_receipt(api, vendor["id"], mm.today, main, g2), 201)
    inventory_closing.close_until(year_month(last_month))

    # 1. The closing state: no month closed by an earlier test, at most the months before last month
    state = inventory_closing.state()
    prior = state["lastClosedMonth"]
    assert prior in (None, year_month(month_before))
    assert state["nextTargetMonth"] == year_month(last_month)

    # 2. Close M-1: the company's first open month becomes M, and the month row of I is confirmed
    closed = expect(inventory_closing.close_month(year_month(last_month)), 200)
    assert closed["closedMonth"] == year_month(last_month)
    assert _close_year_month(db, settings.company_code) == db_year_month(mm.today)
    row = _month_row(db, item_id, main, last_month)
    assert row is not None
    for name, value in TS007_MONTH_ROW.items():
        assert row[name] == value, f"{name}: {row[name]} != {value}"

    # 3. M-1 is the last closed month, M the next target
    state = inventory_closing.state()
    assert state["lastClosedMonth"] == year_month(last_month)
    assert state["nextTargetMonth"] == year_month(mm.today)

    # 4. A receipt dated in the closed month is refused, nothing saved
    receipts_before = _count(db, "SELECT count(*) FROM mm_goods_receipt WHERE vendor_id = %s", vendor["id"])
    late = [receipt_line(item_id, TS007_LATE_QTY, TS007_LATE_RCPT_PRC, main)]
    expect_problem(create_goods_receipt(error_lang, vendor["id"], late_day, main, late), 422, "MM-E-002")
    assert _count(db, "SELECT count(*) FROM mm_goods_receipt WHERE vendor_id = %s", vendor["id"]) == receipts_before
    assert _moves_on(db, item_id, late_day) == 0

    # 5. A shipment dated in the closed month goes through the same check: no shipment, invoice or issue
    r = create_direct_shipment(
        error_lang, customer["id"], late_day, main, item_id, TS007_LATE_QTY, TS007_LATE_SHIP_PRC, mm.no_tax_id
    )
    expect_problem(r, 422, "MM-E-002")
    assert _shipments(db, customer["id"]) == 1
    assert _invoices(db, customer["id"]) == 1
    assert len(_issues(db, item_id)) == 1
    assert _moves_on(db, item_id, late_day) == 0

    # 6. The current month cannot be closed; the company month stays M
    expect_problem(inventory_closing.close_month(year_month(mm.today), error_lang), 422, "MM-E-402")
    assert _close_year_month(db, settings.company_code) == db_year_month(mm.today)

    # 7. Cancel M-1: the company month goes back, no confirmed month row of M-1 is left
    reopened = expect(cancel_closing(api, year_month(last_month)), 200)
    assert reopened["reopenedMonth"] == year_month(last_month)
    expected_month = None if prior is None else db_year_month(last_month)
    assert _close_year_month(db, settings.company_code) == expected_month
    assert _month_rows(db, item_id, last_month) == 0

    # 8. The same receipt as step 4 is saved now
    expect(create_goods_receipt(api, vendor["id"], late_day, main, late), 201)
    assert _moves_on(db, item_id, late_day) == 1


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("MM-TS-008")
@pytest.mark.br("MM-BR-001")
@pytest.mark.br("MM-BR-002")
@pytest.mark.br("MM-BR-009")
@pytest.mark.br("MM-BR-010")
@pytest.mark.br("MM-BR-401")
@pytest.mark.br("MM-BR-402")
@pytest.mark.br("MM-BR-403")
@pytest.mark.parametrize(
    ("negative_stock_mode", "first_code", "closing_qty"), TS008_BY_MODE, indirect=["negative_stock_mode"]
)
def test_month_end_negative_stock_and_closing_per_negative_stock_mode(
    api,
    db,
    error_lang,
    negative_stock_mode,
    first_code,
    closing_qty,
    inventory_closing,
    mm,
    vendor,
    customer,
    data_key,
    base_codes,
):
    main = mm.main_warehouse_id
    last_month = last_month_day(mm.today, 1)
    allow_in_month = negative_stock_mode == "ALLOW_IN_MONTH"

    # Prerequisite data: a new item J for this mode, G1 on M-1/5
    item = create_stock_item(api, f"{data_key}J", base_codes["ITEM_CLASS"][0])
    item_id = item["id"]
    day, qty, prc = TS008_G1
    g1 = [receipt_line(item_id, qty, prc, main)]
    expect(create_goods_receipt(api, vendor["id"], last_month_day(mm.today, day), main, g1), 201)
    inventory_closing.close_until(year_month(last_month))

    # 1. Ship 5 on M-1/10 with 2 in stock: the month would end at -3
    day, ship_qty, ship_prc = TS008_SHIP
    ship_dt = last_month_day(mm.today, day)
    r = create_direct_shipment(error_lang, customer["id"], ship_dt, main, item_id, ship_qty, ship_prc, mm.no_tax_id)
    args = expect_problem(r, 422, first_code)["args"]
    assert args[0] == item["itemCd"]
    assert args[1] == DEFAULT_WAREHOUSE
    if allow_in_month:
        assert args[2] == db_year_month(last_month)
        assert dec(args[3]) == TS008_MONTH_END
    else:
        assert dec(args[2]) == TS008_ONHAND_AT_STEP1
        assert dec(args[3]) == ship_qty
    # The whole save rolled back
    assert _shipments(db, customer["id"]) == 0
    assert _invoices(db, customer["id"]) == 0
    assert _issues(db, item_id) == []

    # 2. G2: 3 more on M-1/12
    day, qty, prc = TS008_G2
    g2 = [receipt_line(item_id, qty, prc, main)]
    expect(create_goods_receipt(api, vendor["id"], last_month_day(mm.today, day), main, g2), 201)

    # 3. The same shipment: -3 on M-1/10 only, 0 at the month end
    if allow_in_month:
        r = create_direct_shipment(api, customer["id"], ship_dt, main, item_id, ship_qty, ship_prc, mm.no_tax_id)
        expect(r, 201)
        issues = _issues(db, item_id)
        assert len(issues) == 1
        assert issues[0]["qty"] == -ship_qty
        assert issues[0]["negative_stock"] is True
        assert _invoices(db, customer["id"]) == 1
    else:
        r = create_direct_shipment(error_lang, customer["id"], ship_dt, main, item_id, ship_qty, ship_prc, mm.no_tax_id)
        args = expect_problem(r, 422, "MM-E-009")["args"]
        assert args[0] == item["itemCd"]
        assert args[1] == DEFAULT_WAREHOUSE
        assert args[2] == ship_dt.isoformat()
        assert dec(args[3]) == TS008_MONTH_END
        assert _shipments(db, customer["id"]) == 0
        assert _issues(db, item_id) == []

    # 4. Close M-1: J ends the month at 0 (ALLOW_IN_MONTH) or 5 (DENY)
    closed = expect(inventory_closing.close_month(year_month(last_month)), 200)
    assert closed["closedMonth"] == year_month(last_month)
    row = _month_row(db, item_id, main, last_month)
    assert row is not None
    assert row["bal_qty"] == closing_qty

    # 5. Cancel M-1
    reopened = expect(cancel_closing(api, year_month(last_month)), 200)
    assert reopened["reopenedMonth"] == year_month(last_month)

    # Cleanup: J's M-1 month-end balance back to 0, so a later closing does not see this test's stock
    left = dec(get_item(api, item_id)["onhandQty"])
    if left > 0:
        cleanup_dt = last_month_day(mm.today, TS008_CLEANUP_DAY)
        r = create_direct_shipment(api, customer["id"], cleanup_dt, main, item_id, left, ship_prc, mm.no_tax_id)
        expect(r, 201)
    assert dec(get_item(api, item_id)["onhandQty"]) == 0


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("MM-TS-018")
@pytest.mark.br("MM-BR-402")
@pytest.mark.br("MM-BR-403")
@pytest.mark.br("MM-BR-416")
@pytest.mark.br("MM-BR-417")
@pytest.mark.br("MM-BR-418")
@pytest.mark.br("MM-BR-419")
@pytest.mark.br("MM-BR-420")
@pytest.mark.br("MM-BR-421")
@pytest.mark.parametrize("negative_stock_mode", ["DENY"], indirect=True)
def test_cost_adjustment_is_calculated_edited_and_confirmed_by_the_closing(
    api,
    db,
    settings,
    run_id,
    error_lang,
    negative_stock_mode,
    cost_adjustment_edit,
    inventory_closing,
    mm,
    vendor,
    stock_item,
    customer,
):
    item_id = stock_item["id"]
    main = mm.main_warehouse_id
    last_month = last_month_day(mm.today, 1)
    month = year_month(last_month)
    reason = run_id

    # Prerequisite data: editing off, two receipts and two shipments last month
    put_inventory_setting(api, allowCostAdjustmentEdit=False)
    for (r_day, r_qty, r_prc), (s_day, s_qty, s_prc) in zip(TS018_RECEIPTS, TS018_SHIPMENTS, strict=True):
        lines = [receipt_line(item_id, r_qty, r_prc, main)]
        expect(create_goods_receipt(api, vendor["id"], last_month_day(mm.today, r_day), main, lines), 201)
        r = create_direct_shipment(
            api, customer["id"], last_month_day(mm.today, s_day), main, item_id, s_qty, s_prc, mm.no_tax_id
        )
        expect(r, 201)
    inventory_closing.close_until(month)
    company_month = _close_year_month(db, settings.company_code)

    # 1. Calculate M-1: a DRAFT cost adjustment A1; movements, month rows and the company month do not change
    a1 = expect(calculate_closing(api, month), 201)
    assert re.fullmatch(rf"CA{last_month:%y%m}\d{{4}}", a1["adjustNo"]), a1["adjustNo"]
    assert _close_year_month(db, settings.company_code) == company_month
    filled = _count(
        db,
        "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s AND document_dt BETWEEN %s AND %s"
        " AND period_avg_amt IS NOT NULL",
        item_id,
        last_month,
        mm.today.replace(day=1) - dt.timedelta(days=1),
    )
    assert filled == 0
    assert _month_rows(db, item_id, last_month) == 0

    # 2. The line of I
    document = get_cost_adjustment(api, a1["costAdjustmentId"])
    assert document["status"] == "DRAFT"
    line = _line_of(document, item_id)
    _assert_line(line, TS018_A1_LINE)

    # 3. The setting does not allow editing
    r = put_cost_adjustment_line(error_lang, a1["costAdjustmentId"], line, TS018_FIRST_EDIT, reason)
    expect_problem(r, 422, "MM-E-420")
    line = _line_of(get_cost_adjustment(api, a1["costAdjustmentId"]), item_id)
    assert dec(line["adjustAmt"]) == TS018_A1_LINE["adjustAmt"]

    # 4. Allow editing
    put_inventory_setting(api, allowCostAdjustmentEdit=True)

    # 5. An edit needs a reason
    r = put_cost_adjustment_line(error_lang, a1["costAdjustmentId"], line, TS018_FIRST_EDIT, None)
    expect_problem(r, 422, "MM-E-421")
    line = _line_of(get_cost_adjustment(api, a1["costAdjustmentId"]), item_id)
    assert dec(line["adjustAmt"]) == TS018_A1_LINE["adjustAmt"]

    # 6. The edit with a reason keeps the computed adjustment
    saved = expect(put_cost_adjustment_line(api, a1["costAdjustmentId"], line, TS018_FIRST_EDIT, reason), 200)
    assert dec(saved["adjustAmt"]) == TS018_FIRST_EDIT
    assert dec(saved["calcAdjustAmt"]) == TS018_A1_LINE["calcAdjustAmt"]
    edit = _one(db, "SELECT edit_reason FROM mm_cost_adjustment_line WHERE id = %s", line["lineId"])
    assert edit is not None
    assert edit["edit_reason"] == reason

    # 7. G3 in the calculated month
    day, qty, prc = TS018_G3
    g3 = [receipt_line(item_id, qty, prc, main)]
    expect(create_goods_receipt(api, vendor["id"], last_month_day(mm.today, day), main, g3), 201)

    # 8. The confirm sees the changed movements: A1 stays DRAFT, the company month does not move
    expect_problem(close_inventory(error_lang, month, a1["costAdjustmentId"]), 409, "MM-E-418")
    assert get_cost_adjustment(api, a1["costAdjustmentId"])["status"] == "DRAFT"
    assert _close_year_month(db, settings.company_code) == company_month

    # 9. Calculate again: a new A2 replaces A1, and the edit of A1 is gone
    a2 = expect(calculate_closing(api, month), 201)
    assert a2["costAdjustmentId"] != a1["costAdjustmentId"]
    assert _count(db, "SELECT count(*) FROM mm_cost_adjustment WHERE id = %s", a1["costAdjustmentId"]) == 0
    line = _line_of(get_cost_adjustment(api, a2["costAdjustmentId"]), item_id)
    _assert_line(line, TS018_A2_LINE)

    # 10. Edit A2
    saved = expect(put_cost_adjustment_line(api, a2["costAdjustmentId"], line, TS018_SECOND_EDIT, reason), 200)
    assert dec(saved["adjustAmt"]) == TS018_SECOND_EDIT

    # 11. Confirm A2: the month is closed with the edited difference in MAIN
    closed = expect(close_inventory(api, month, a2["costAdjustmentId"]), 200)
    assert closed["closedMonth"] == month
    assert closed["adjustNo"] == a2["adjustNo"]
    document = get_cost_adjustment(api, a2["costAdjustmentId"])
    header = _one(db, "SELECT status, confirmed_by FROM mm_cost_adjustment WHERE id = %s", a2["costAdjustmentId"])
    assert header is not None
    assert header["status"] == "CONFIRMED"
    # The test user calculated and confirmed it
    assert header["confirmed_by"]
    assert header["confirmed_by"] == document["calculatedBy"]
    line = _line_of(document, item_id)
    diff = _one(db, "SELECT diff_warehouse_id FROM mm_cost_adjustment_line WHERE id = %s", line["lineId"])
    assert diff is not None
    assert diff["diff_warehouse_id"] == main
    assert line["diffWarehouseCode"] == DEFAULT_WAREHOUSE
    issues = _issues(db, item_id)
    assert len(issues) == len(TS018_SHIPMENTS)
    assert all(issue["period_avg_amt"] == TS018_ISSUE_PERIOD_AVG_AMT for issue in issues)
    row = _month_row(db, item_id, main, last_month)
    assert row is not None
    for name, value in TS018_MONTH_ROW.items():
        assert row[name] == value, f"{name}: {row[name]} != {value}"

    # 12. A confirmed document cannot be edited
    r = put_cost_adjustment_line(error_lang, a2["costAdjustmentId"], line, TS018_EDIT_AFTER_CONFIRM, reason)
    expect_problem(r, 409, "MM-E-419")
    line = _line_of(get_cost_adjustment(api, a2["costAdjustmentId"]), item_id)
    assert dec(line["adjustAmt"]) == TS018_SECOND_EDIT

    # 13. Cancel M-1: A2 is cancelled and no confirmed month row of M-1 is left
    reopened = expect(cancel_closing(api, month), 200)
    assert reopened["reopenedMonth"] == month
    assert get_cost_adjustment(api, a2["costAdjustmentId"])["status"] == "CANCELLED"
    assert _month_rows(db, item_id, last_month) == 0
