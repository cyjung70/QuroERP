"""MM moving average cost after two receipts, and the issue cost of a shipment.

Scenario MM-TS-006 (tester/docs/scenarios/MM/MM-TS-006.md), a regression of the old absolute-value cost bug. The
expected cost and quantities are the scenario's values; the cost formula is not computed here (tester/AGENTS.md §5.3).
"""

from __future__ import annotations

from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.data import (
    code_in_use,
    create_direct_shipment,
    create_goods_receipt,
    create_unplanned_receipt,
    dec,
    delete_unplanned_receipt,
    expect,
    expect_problem,
    get_item,
    receipt_line,
)

NEGATIVE_STOCK_MODES = ["ALLOW_IN_MONTH", "DENY"]

# Inputs of the scenario steps
FREE_RECEIPT_QTY = 1
FREE_RECEIPT_AMT = 0
COST_ZERO_SHIP_QTY = 1
COST_ZERO_SHIP_PRC = 9
RECEIPT_QTY = 10
FIRST_RECEIPT_PRC = 100
SECOND_RECEIPT_PRC = 200
SHIP_QTY = 5
SHIP_PRC = 300

# Expected values of the scenario ("기대 결과")
ONHAND_AFTER_RECEIPTS = Decimal(20)
MOVING_AVERAGE_COST = Decimal(150)
STANDARD_PURCHASE_PRICE = Decimal(200)
ISSUE_QTY = Decimal(-5)
ISSUE_PRC = Decimal(150)
ISSUE_AMOUNT = Decimal(-750)
ONHAND_AFTER_SHIPMENT = Decimal(15)


def _issues(db: psycopg.Connection, item_id: int) -> list[dict[str, Any]]:
    """The item's sales issue (DN) movements."""
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(
            "SELECT qty, prc, amount FROM mm_goods_movement WHERE item_id = %s AND mov_type = 'DN' ORDER BY id",
            (item_id,),
        )
        return cur.fetchall()


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _onhand(db: psycopg.Connection, item_id: int) -> Decimal:
    with db.cursor() as cur:
        cur.execute("SELECT coalesce(sum(onhand_qty), 0) FROM mm_onhand WHERE item_id = %s", (item_id,))
        return cur.fetchone()[0]


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.country("US")
@pytest.mark.ts("MM-TS-006")
@pytest.mark.br("MM-BR-005")
@pytest.mark.br("MM-BR-110")
@pytest.mark.br("MM-BR-111")
@pytest.mark.br("SD-BR-111")
@pytest.mark.br("SD-BR-114")
@pytest.mark.br("SD-BR-163")
@pytest.mark.parametrize("negative_stock_mode", NEGATIVE_STOCK_MODES, indirect=True)
def test_two_receipts_set_moving_average_cost_and_shipment_issues_at_that_cost(
    api, db, error_lang, negative_stock_mode, mm, vendor, stock_item, customer
):
    item_id = stock_item["id"]
    main = mm.main_warehouse_id
    dept = code_in_use(api, "DEPARTMENT")

    # 1. Free unplanned receipt U0: on-hand 1 at cost 0
    u0 = expect(create_unplanned_receipt(api, mm.today, dept, main, item_id, FREE_RECEIPT_QTY, FREE_RECEIPT_AMT), 201)

    # 2. Shipping stock whose cost is 0 is refused, in ko and en
    r = create_direct_shipment(
        error_lang, customer["id"], mm.today, main, item_id, COST_ZERO_SHIP_QTY, COST_ZERO_SHIP_PRC, mm.no_tax_id
    )
    problem = expect_problem(r, 422, "SD-E-114")
    assert problem["args"][0] == stock_item["itemCd"]
    assert _count(db, "SELECT count(*) FROM sd_shipment WHERE customer_id = %s", customer["id"]) == 0
    assert _count(db, "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s", customer["id"]) == 0
    assert _issues(db, item_id) == []

    # 3. Delete U0 with the updatedAt of step 1: on-hand back to 0
    expect(delete_unplanned_receipt(api, u0), 204)
    assert _onhand(db, item_id) == 0

    # 4. and 5. Two direct receipts of 10 at 100 and at 200
    for prc in (FIRST_RECEIPT_PRC, SECOND_RECEIPT_PRC):
        expect(
            create_goods_receipt(api, vendor["id"], mm.today, main, [receipt_line(item_id, RECEIPT_QTY, prc, main)]),
            201,
        )

    # 6. On-hand, moving average cost and standard purchase price (the last receipt price)
    item = get_item(api, item_id)
    assert dec(item["onhandQty"]) == ONHAND_AFTER_RECEIPTS
    assert dec(item["mvgCost"]) == MOVING_AVERAGE_COST
    assert dec(item["usdPrc"]) == STANDARD_PURCHASE_PRICE

    # 7. Ship 5: the issue movement is at the moving average cost, amount with the sign of qty
    expect(create_direct_shipment(api, customer["id"], mm.today, main, item_id, SHIP_QTY, SHIP_PRC, mm.no_tax_id), 201)
    issues = _issues(db, item_id)
    assert len(issues) == 1
    assert issues[0]["qty"] == ISSUE_QTY
    assert issues[0]["prc"] == ISSUE_PRC
    assert issues[0]["amount"] == ISSUE_AMOUNT

    # 8. The issue does not change the cost
    item = get_item(api, item_id)
    assert dec(item["onhandQty"]) == ONHAND_AFTER_SHIPMENT
    assert dec(item["mvgCost"]) == MOVING_AVERAGE_COST
