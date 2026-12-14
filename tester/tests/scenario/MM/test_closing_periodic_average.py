"""MM month total average cost by the closing, the moving average of the next month, and the closing cancel.

Scenario MM-TS-017 (tester/docs/scenarios/MM/MM-TS-017.md): movements keep both the moving average and the month total
average, the month row keeps the month total average. Dates are counted from the company today: M-1/10 is the 10th of
last month. The inventory_closing fixture closes the months before last month first (close_until) and cancels every
closed month after the test. Amounts are compared as Decimal with the scenario's values; the average formulas are not
computed here (tester/AGENTS.md §5.3). No country marker: tax code NONE and whole prices give the same results on a US
and a KR test DB.
"""

from __future__ import annotations

import datetime as dt
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.data import (
    cancel_closing,
    create_direct_shipment,
    create_goods_receipt,
    db_year_month,
    expect,
    last_month_day,
    receipt_line,
    year_month,
)

# Prerequisite movements of item I in M-1, in date order: (kind, day of M-1, qty, price)
RECEIPT, SHIPMENT = "G", "H"
LAST_MONTH_MOVES = [
    (RECEIPT, 1, 100, 10),
    (RECEIPT, 5, 100, 16),
    (SHIPMENT, 10, 150, 30),
    (RECEIPT, 20, 100, 19),
    (SHIPMENT, 25, 100, 30),
]
# G4 today (M)
G4_QTY, G4_PRC = 50, 21

# Step 1 (scenario table "기대 결과")
ISSUE_AMOUNTS = [Decimal(-1950), Decimal(-1700)]
MOVING_AVG_BEFORE = Decimal(19)
STOCK_VALUE_BEFORE = Decimal(1900)

# Step 3
RECEIPT_PERIOD_AMTS = [Decimal(1000), Decimal(1600), Decimal(1900)]
PERIOD_AVG_PRC = Decimal(15)
ISSUE_PERIOD_AMTS = [Decimal(-2250), Decimal(-1500)]
ISSUE_DIFF_TOTAL = Decimal(-100)
MONTH_ROW = {
    "bas_qty": 0,
    "bas_amt": 0,
    "rcpt_qty": 300,
    "rcpt_amt": 4500,
    "issue_qty": 250,
    "issue_amt": 3750,
    "bal_qty": 50,
    "bal_amt": 750,
    "period_avg_prc": 15,
}
G4_AMOUNT = Decimal(1050)
STOCK_VALUE_AFTER = Decimal(1800)
MOVING_AVG_AFTER = Decimal(18)


def _moves(db: psycopg.Connection, item_id: int) -> list[dict[str, Any]]:
    """The item's movements in date order."""
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(
            "SELECT document_dt, qty, prc, amount, period_avg_prc, period_avg_amt FROM mm_goods_movement"
            " WHERE item_id = %s ORDER BY document_dt, id",
            (item_id,),
        )
        return cur.fetchall()


def _in_month(moves: list[dict[str, Any]], first: dt.date, next_first: dt.date) -> list[dict[str, Any]]:
    return [m for m in moves if first <= m["document_dt"] < next_first]


def _item_cost(db: psycopg.Connection, item_id: int) -> dict[str, Any]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute("SELECT mvg_cost, stk_val FROM bc_item WHERE id = %s", (item_id,))
        row = cur.fetchone()
    assert row is not None
    return row


def _month_row(db: psycopg.Connection, item_id: int, warehouse: int, day: dt.date) -> dict[str, Any] | None:
    """The month row of the item in the warehouse, summed over its Location and Lot rows; None when there is none."""
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(
            "SELECT sum(bas_qty) AS bas_qty, sum(bas_amt) AS bas_amt, sum(rcpt_qty) AS rcpt_qty,"
            " sum(rcpt_amt) AS rcpt_amt, sum(issue_qty) AS issue_qty, sum(issue_amt) AS issue_amt,"
            " sum(bal_qty) AS bal_qty, sum(bal_amt) AS bal_amt, max(period_avg_prc) AS period_avg_prc, count(*) AS n"
            " FROM mm_monthly_inventory WHERE item_id = %s AND warehouse_id = %s AND year_month = %s",
            (item_id, warehouse, db_year_month(day)),
        )
        row = cur.fetchone()
    return None if row is None or row["n"] == 0 else row


def _assert_before_closing(
    db: psycopg.Connection, item_id: int, receipts: list[dict[str, Any]], issues: list[dict[str, Any]]
) -> None:
    """Steps 1 and 5: issue amounts by moving average, no month total average, moving average 19."""
    assert [m["amount"] for m in issues] == ISSUE_AMOUNTS
    for move in receipts + issues:
        assert move["period_avg_prc"] is None, move
        assert move["period_avg_amt"] is None, move
    cost = _item_cost(db, item_id)
    assert cost["mvg_cost"] == MOVING_AVG_BEFORE
    assert cost["stk_val"] == STOCK_VALUE_BEFORE


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("MM-TS-017")
@pytest.mark.br("MM-BR-005")
@pytest.mark.br("MM-BR-006")
@pytest.mark.br("MM-BR-402")
@pytest.mark.br("MM-BR-403")
@pytest.mark.br("MM-BR-409")
@pytest.mark.br("MM-BR-410")
@pytest.mark.br("MM-BR-412")
@pytest.mark.br("MM-BR-413")
@pytest.mark.br("SD-BR-163")
@pytest.mark.parametrize("negative_stock_mode", ["DENY"], indirect=True)
def test_closing_sets_month_total_average_and_recalculates_next_month_moving_average(
    api, db, negative_stock_mode, inventory_closing, mm, vendor, stock_item, customer
):
    item_id = stock_item["id"]
    main = mm.main_warehouse_id
    last_month = last_month_day(mm.today, 1)
    this_month = mm.today.replace(day=1)
    month = year_month(last_month)

    # Prerequisite data: G1, G2, H1, G3, H2 last month, G4 today
    for kind, day, qty, prc in LAST_MONTH_MOVES:
        move_dt = last_month_day(mm.today, day)
        if kind == RECEIPT:
            r = create_goods_receipt(api, vendor["id"], move_dt, main, [receipt_line(item_id, qty, prc, main)])
        else:
            r = create_direct_shipment(api, customer["id"], move_dt, main, item_id, qty, prc, mm.no_tax_id)
        expect(r, 201)
    expect(create_goods_receipt(api, vendor["id"], mm.today, main, [receipt_line(item_id, G4_QTY, G4_PRC, main)]), 201)
    inventory_closing.close_until(month)

    # 1. Before the closing
    moves = _in_month(_moves(db, item_id), last_month, this_month)
    receipts = [m for m in moves if m["qty"] > 0]
    issues = [m for m in moves if m["qty"] < 0]
    assert len(receipts) == len(RECEIPT_PERIOD_AMTS)
    assert len(issues) == len(ISSUE_AMOUNTS)
    _assert_before_closing(db, item_id, receipts, issues)

    # 2. Close M-1 without warnings
    closed = expect(inventory_closing.close_month(month), 200)
    assert closed["closedMonth"] == month
    # The scenario expects an empty warning list; a result without the member has no warnings either
    assert not closed.get("warnings")

    # 3. Month total average 15 in the M-1 movements and month row; the moving average of M is recalculated
    all_moves = _moves(db, item_id)
    moves = _in_month(all_moves, last_month, this_month)
    receipts = [m for m in moves if m["qty"] > 0]
    issues = [m for m in moves if m["qty"] < 0]
    assert [m["period_avg_amt"] for m in receipts] == RECEIPT_PERIOD_AMTS
    assert [m["period_avg_prc"] for m in issues] == [PERIOD_AVG_PRC] * len(issues)
    assert [m["period_avg_amt"] for m in issues] == ISSUE_PERIOD_AMTS
    assert sum(m["period_avg_amt"] for m in issues) - sum(m["amount"] for m in issues) == ISSUE_DIFF_TOTAL
    row = _month_row(db, item_id, main, last_month)
    assert row is not None
    for name, value in MONTH_ROW.items():
        assert row[name] == Decimal(value), f"{name}: {row[name]} != {value}"
    g4 = [m for m in all_moves if m["document_dt"] >= this_month]
    assert len(g4) == 1
    assert g4[0]["prc"] == G4_PRC
    assert g4[0]["amount"] == G4_AMOUNT
    cost = _item_cost(db, item_id)
    assert cost["stk_val"] == STOCK_VALUE_AFTER
    assert cost["mvg_cost"] == MOVING_AVG_AFTER

    # 4. Cancel M-1
    reopened = expect(cancel_closing(api, month), 200)
    assert reopened["reopenedMonth"] == month

    # 5. Back to the values before the closing, no confirmed month row of M-1
    moves = _in_month(_moves(db, item_id), last_month, this_month)
    receipts = [m for m in moves if m["qty"] > 0]
    issues = [m for m in moves if m["qty"] < 0]
    _assert_before_closing(db, item_id, receipts, issues)
    assert _month_row(db, item_id, main, last_month) is None
