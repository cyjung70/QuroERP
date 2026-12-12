"""MM receipt delete after an issue: the receipt reversal is a stock decrease and follows the negative stock mode.

Scenario MM-TS-005 (tester/docs/scenarios/MM/MM-TS-005.md). The expected results are the scenario's table per mode;
stock movements are checked only with SELECT on the test DB.
"""

from __future__ import annotations

from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.data import (
    DEFAULT_WAREHOUSE,
    create_direct_shipment,
    create_goods_receipt,
    dec,
    delete_goods_receipt,
    expect,
    expect_problem,
    get_goods_receipt,
    get_item,
    receipt_line,
)

# Prerequisite data of the scenario
RECEIPT_QTY = 10
RECEIPT_PRC = 5
SHIP_QTY = 8
SHIP_PRC = 9
ONHAND_AFTER_SHIPMENT = Decimal(2)

# Expected results per mode (scenario table "기대 결과")
EXPECTED_BY_MODE = [
    pytest.param("DENY", "MM-E-001", id="DENY"),
    pytest.param("ALLOW_IN_MONTH", "MM-E-010", id="ALLOW_IN_MONTH"),
]


def _movements(db: psycopg.Connection, item_id: int) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(
            "SELECT id, mov_type, qty, ref_key, parent_movement_id FROM mm_goods_movement"
            " WHERE item_id = %s ORDER BY id",
            (item_id,),
        )
        return cur.fetchall()


def _receipt_exists(db: psycopg.Connection, gr_id: int) -> bool:
    with db.cursor() as cur:
        cur.execute("SELECT count(*) FROM mm_goods_receipt WHERE id = %s", (gr_id,))
        return cur.fetchone()[0] == 1


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.country("US")
@pytest.mark.ts("MM-TS-005")
@pytest.mark.br("MM-BR-001")
@pytest.mark.br("MM-BR-002")
@pytest.mark.br("MM-BR-010")
@pytest.mark.br("MM-BR-602")
@pytest.mark.br("MM-BR-603")
@pytest.mark.parametrize(("negative_stock_mode", "expected_code"), EXPECTED_BY_MODE, indirect=["negative_stock_mode"])
def test_receipt_delete_after_issue_is_refused_by_negative_stock_mode(
    api, db, error_lang, negative_stock_mode, expected_code, mm, vendor, stock_item, customer
):
    item_id = stock_item["id"]
    main = mm.main_warehouse_id
    gr = expect(
        create_goods_receipt(
            api, vendor["id"], mm.today, main, [receipt_line(item_id, RECEIPT_QTY, RECEIPT_PRC, main)]
        ),
        201,
    )
    expect(create_direct_shipment(api, customer["id"], mm.today, main, item_id, SHIP_QTY, SHIP_PRC, mm.no_tax_id), 201)
    assert dec(get_item(api, item_id)["onhandQty"]) == ONHAND_AFTER_SHIPMENT
    moves_before = _movements(db, item_id)

    # 1. Delete G with the updatedAt just read: the reversal of 10 would leave -8, refused in both modes
    problem = expect_problem(delete_goods_receipt(error_lang, get_goods_receipt(api, gr["id"])), 422, expected_code)
    args = problem["args"]
    assert args[0] == stock_item["itemCd"]
    assert args[1] == DEFAULT_WAREHOUSE
    if negative_stock_mode == "DENY":
        assert dec(args[2]) == ONHAND_AFTER_SHIPMENT
        assert dec(args[3]) == RECEIPT_QTY
    else:
        assert args[2] == mm.today.strftime("%Y%m")

    # 2. On-hand is unchanged
    assert dec(get_item(api, item_id)["onhandQty"]) == ONHAND_AFTER_SHIPMENT

    # DB: the receipt is still there and no reversal movement was saved (the whole save rolled back)
    assert _receipt_exists(db, gr["id"])
    moves = _movements(db, item_id)
    assert moves == moves_before
    assert all(m["parent_movement_id"] is None for m in moves)
