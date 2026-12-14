"""MM inventory closing across a year boundary, and the carry-over of a month without movements.

Scenario MM-TS-015 (tester/docs/scenarios/MM/MM-TS-015.md), a regression of the old closing that added the balances of
the months around a missing one and counted months by YYYYMM subtraction. Year Y is this year from March on, last year
in January and February, so Y-1/12, Y/01 and Y/02 are always closed months before this month. The inventory_closing
fixture closes the earlier months first (close_until) and cancels every closed month after the test. The expected
quantities are the scenario's values. No country marker: tax code NONE and whole amounts give the same results on a US
and a KR test DB.
"""

from __future__ import annotations

import datetime as dt
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.data import (
    cancel_closing,
    code_in_use,
    create_stock_item,
    create_unplanned_receipt,
    db_year_month,
    expect,
    expect_problem,
    year_month,
)

# First month in which Y is this year (scenario "사전 데이터")
FIRST_MONTH_OF_THIS_YEAR = 3

# Prerequisite receipts: (month offset from Y/01: -1 = Y-1/12, day, qty, amount) per item
I_RECEIPTS = [(-1, 10, 10, 100), (0, 15, 1, 10), (1, 10, 5, 50)]
J_RECEIPTS = [(-1, 10, 10, 100), (1, 10, 5, 50)]

# Steps 3 and 4: a receipt of I in the closed December, then in the open January
LATE_DEC_DAY, LATE_JAN_DAY, LATE_QTY, LATE_AMT = 20, 20, 1, 10

# Expected month rows (scenario table "기대 결과")
DEC_BAL = {"I": 10, "J": 10}
JAN_I = {"bas_qty": 10, "rcpt_qty": 2, "issue_qty": 0, "bal_qty": 12}
JAN_J = {"bas_qty": 10, "bal_qty": 10}
FEB_I = {"bas_qty": 12, "rcpt_qty": 5, "bal_qty": 17}
FEB_J = {"bas_qty": 10, "rcpt_qty": 5, "bal_qty": 15}


def _year(today: dt.date) -> int:
    return today.year if today.month >= FIRST_MONTH_OF_THIS_YEAR else today.year - 1


def _month(year: int, offset: int, day: int = 1) -> dt.date:
    """Day `day` of Y/01 moved by `offset` months (-1 = Y-1/12)."""
    return dt.date(year - 1, 12, day) if offset < 0 else dt.date(year, 1 + offset, day)


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _close_year_month(db: psycopg.Connection, company_code: str) -> str | None:
    with db.cursor() as cur:
        cur.execute("SELECT close_year_month FROM bc_company WHERE company_code = %s", (company_code,))
        row = cur.fetchone()
    assert row is not None, f"Company {company_code} is not in the test DB"
    return row[0]


def _month_row(db: psycopg.Connection, item_id: int, warehouse: int, day: dt.date) -> dict[str, Any] | None:
    """The confirmed month row of the item in the warehouse, summed over its Location and Lot rows; None when none."""
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(
            "SELECT sum(bas_qty) AS bas_qty, sum(rcpt_qty) AS rcpt_qty, sum(issue_qty) AS issue_qty,"
            " sum(bal_qty) AS bal_qty, count(*) AS n FROM mm_monthly_inventory"
            " WHERE item_id = %s AND warehouse_id = %s AND year_month = %s",
            (item_id, warehouse, db_year_month(day)),
        )
        row = cur.fetchone()
    return None if row is None or row["n"] == 0 else row


def _assert_row(row: dict[str, Any] | None, expected: dict[str, int], label: str) -> None:
    assert row is not None, f"No month row of {label}"
    for name, value in expected.items():
        assert row[name] == value, f"{label} {name}: {row[name]} != {value}"


def _moves_on(db: psycopg.Connection, item_id: int, day: dt.date) -> int:
    return _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s AND document_dt = %s", item_id, day)


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("MM-TS-015")
@pytest.mark.br("MM-BR-004")
@pytest.mark.br("MM-BR-006")
@pytest.mark.br("MM-BR-401")
@pytest.mark.br("MM-BR-402")
@pytest.mark.br("MM-BR-403")
@pytest.mark.br("MM-BR-406")
@pytest.mark.parametrize("negative_stock_mode", ["DENY"], indirect=True)
def test_closing_crosses_the_year_and_carries_a_month_without_movements(
    api, db, settings, error_lang, negative_stock_mode, inventory_closing, mm, data_key, base_codes
):
    main = mm.main_warehouse_id
    year = _year(mm.today)
    dec_month, jan_month, feb_month = (_month(year, offset) for offset in (-1, 0, 1))
    dept = code_in_use(api, "DEPARTMENT")
    item_class = base_codes["ITEM_CLASS"][0]

    # Prerequisite data: items I and J, unplanned receipts in Y-1/12, Y/01 (I only) and Y/02
    items = {name: create_stock_item(api, f"{data_key}{name}", item_class)["id"] for name in ("I", "J")}
    for name, receipts in (("I", I_RECEIPTS), ("J", J_RECEIPTS)):
        for offset, day, qty, amount in receipts:
            r = create_unplanned_receipt(api, _month(year, offset, day), dept, main, items[name], qty, amount)
            expect(r, 201)
    inventory_closing.close_until(year_month(dec_month))

    # 1. Close Y-1/12
    closed = expect(inventory_closing.close_month(year_month(dec_month)), 200)
    assert closed["closedMonth"] == year_month(dec_month)
    for name, balance in DEC_BAL.items():
        _assert_row(_month_row(db, items[name], main, dec_month), {"bal_qty": balance}, f"{name} {dec_month:%Y-%m}")

    # 2. The next target is January of the next year
    state = inventory_closing.state()
    assert state["lastClosedMonth"] == year_month(dec_month)
    assert state["nextTargetMonth"] == year_month(jan_month)
    assert _close_year_month(db, settings.company_code) == db_year_month(jan_month)

    # 3. A receipt dated in the closed December is refused, no movement
    late_dec = _month(year, -1, LATE_DEC_DAY)
    r = create_unplanned_receipt(error_lang, late_dec, dept, main, items["I"], LATE_QTY, LATE_AMT)
    expect_problem(r, 422, "MM-E-002")
    assert _moves_on(db, items["I"], late_dec) == 0

    # 4. January is still open
    late_jan = _month(year, 0, LATE_JAN_DAY)
    expect(create_unplanned_receipt(api, late_jan, dept, main, items["I"], LATE_QTY, LATE_AMT), 201)
    assert _moves_on(db, items["I"], late_jan) == 1

    # 5. Close Y/01: J has no January movement and still carries its balance
    closed = expect(inventory_closing.close_month(year_month(jan_month)), 200)
    assert closed["closedMonth"] == year_month(jan_month)
    _assert_row(_month_row(db, items["I"], main, jan_month), JAN_I, f"I {jan_month:%Y-%m}")
    j_jan = _month_row(db, items["J"], main, jan_month)
    # An implementation that keeps no row for a month without movements is checked by the J opening of step 6
    if j_jan is not None:
        _assert_row(j_jan, JAN_J, f"J {jan_month:%Y-%m}")

    # 6. Close Y/02
    closed = expect(inventory_closing.close_month(year_month(feb_month)), 200)
    assert closed["closedMonth"] == year_month(feb_month)
    _assert_row(_month_row(db, items["I"], main, feb_month), FEB_I, f"I {feb_month:%Y-%m}")
    _assert_row(_month_row(db, items["J"], main, feb_month), FEB_J, f"J {feb_month:%Y-%m}")

    # 7. Cancel Y/02: no confirmed row of February, the company month goes back
    reopened = expect(cancel_closing(api, year_month(feb_month)), 200)
    assert reopened["reopenedMonth"] == year_month(feb_month)
    for item_id in items.values():
        assert _month_row(db, item_id, main, feb_month) is None
    assert _close_year_month(db, settings.company_code) == db_year_month(feb_month)

    # 8. Close Y/02 again: the same balances
    expect(inventory_closing.close_month(year_month(feb_month)), 200)
    _assert_row(_month_row(db, items["I"], main, feb_month), {"bal_qty": FEB_I["bal_qty"]}, "I again")
    _assert_row(_month_row(db, items["J"], main, feb_month), {"bal_qty": FEB_J["bal_qty"]}, "J again")
