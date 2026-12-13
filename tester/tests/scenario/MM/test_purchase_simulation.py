"""MM purchase simulation: only the shortfall is recommended, open purchase orders count, whole base quantity.

Scenario MM-TS-010 (tester/docs/scenarios/MM/MM-TS-010.md). Every item code starts with PS{run_id}, and each test reads
the source list by its own longer prefix, so no other test's items mix in. The expected base and recommended
quantities are the scenario's values, not calculated again.
"""

from __future__ import annotations

import uuid
from decimal import Decimal
from typing import Any

import psycopg
import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    code_in_use,
    create_item,
    create_purchase_order,
    create_sales_order,
    create_unplanned_receipt,
    dec,
    expect,
    expect_problem,
    num,
)

SOURCES = "/api/mm/purchase-simulations/sources"
SIMULATION_POS = "/api/mm/purchase-simulations/purchase-orders"

pytestmark = [
    pytest.mark.scenario,
    pytest.mark.ts("MM-TS-010"),
    pytest.mark.br("MM-BR-501"),
    pytest.mark.br("MM-BR-503"),
    pytest.mark.br("MM-BR-504"),
    pytest.mark.br("MM-BR-505"),
    pytest.mark.br("MM-BR-506"),
    pytest.mark.br("MM-BR-507"),
    pytest.mark.br("MM-BR-508"),
]

# Prerequisite data of the scenario
P_REORDER_POINT = 110
Q_REORDER_POINT = 50
SV_REORDER_POINT = 10
P_RECEIPT_QTY = 95
P_RECEIPT_AMT = 950
Q_RECEIPT_QTY = 50
Q_RECEIPT_AMT = 500
SO_QTY = 10
SO_PRC = 20
PO_QTY = 3
PO_PRC = 10

# Inputs of the steps
OFFSET_5 = 5
ORDER_P_QTY = 22
ORDER_ZERO_QTY = 0

# Expected results (scenario table "기대 결과")
P_ONHAND = Decimal(95)
P_OPEN_SO = Decimal(10)
P_OPEN_PO = Decimal(3)
P_BASE = Decimal(110)
P_RECOMMENDED = Decimal(22)
Q_ONHAND = Decimal(50)
Q_BASE = Decimal(50)
Q_RECOMMENDED = Decimal(0)
P_BASE_OFFSET_5 = Decimal(116)
P_RECOMMENDED_OFFSET_5 = Decimal(28)
Q_BASE_OFFSET_5 = Decimal(53)
Q_RECOMMENDED_OFFSET_5 = Decimal(3)
DRAFT = "DR"
P_OPEN_PO_AFTER_ORDER = Decimal(25)
P_RECOMMENDED_AFTER_ORDER = Decimal(0)


def _prefix(run_id: str) -> str:
    """PS{run_id} + 4 random hex characters: 15 characters, room for the item suffix in the 18-character code."""
    return f"PS{run_id}{uuid.uuid4().hex[:4].upper()}"


def _sources(api: ApiClient, prefix: str, offset: int) -> dict[str, dict[str, Any]]:
    """The source list rows of the prefix, by item code."""
    rows = expect(api.get(SOURCES, params={"itemCd": prefix, "offset": offset}), 200)
    return {row["itemCd"]: row for row in rows}


def _order(client: ApiClient, vendor_id: int, item_id: int, qty: int):
    request = {"vendorId": vendor_id, "lines": [{"itemId": item_id, "orderQty": num(qty)}]}
    return client.post(SIMULATION_POS, json=request)


def _purchase_orders(db: psycopg.Connection, vendor_id: int) -> int:
    with db.cursor() as cur:
        cur.execute("SELECT count(*) FROM mm_purchase_order WHERE vendor_id = %s", (vendor_id,))
        return cur.fetchone()[0]


def _po_lines(db: psycopg.Connection, po_id: int) -> list[tuple[Any, ...]]:
    with db.cursor() as cur:
        cur.execute(
            "SELECT l.item_id, l.po_qty, h.status FROM mm_purchase_order_line l"
            " JOIN mm_purchase_order h ON h.id = l.purchase_order_id WHERE h.id = %s ORDER BY l.id",
            (po_id,),
        )
        return cur.fetchall()


def test_simulation_recommends_only_the_shortfall_and_counts_open_orders(
    api, db, mm, run_id, vendor, customer, base_codes
):
    prefix = _prefix(run_id)
    item_class = base_codes["ITEM_CLASS"][0]
    main = mm.main_warehouse_id
    dept = code_in_use(api, "DEPARTMENT")
    p = create_item(api, f"{prefix}P", item_class, "INVENTORY", reorderPoint=P_REORDER_POINT)
    q = create_item(api, f"{prefix}Q", item_class, "INVENTORY", reorderPoint=Q_REORDER_POINT)
    sv = create_item(api, f"{prefix}SV", item_class, "SERVICE", reorderPoint=SV_REORDER_POINT)
    expect(create_unplanned_receipt(api, mm.today, dept, main, p["id"], P_RECEIPT_QTY, P_RECEIPT_AMT), 201)
    expect(create_unplanned_receipt(api, mm.today, dept, main, q["id"], Q_RECEIPT_QTY, Q_RECEIPT_AMT), 201)
    expect(create_sales_order(api, customer["id"], mm.today, [(p["id"], SO_QTY, SO_PRC)], mm.no_tax_id), 201)
    expect(create_purchase_order(api, vendor["id"], mm.today, [(p["id"], PO_QTY, PO_PRC)]), 201)

    # 1. Offset 0: P and Q, no Service item; P recommends the shortfall, Q at its base recommends 0
    rows = _sources(api, prefix, 0)
    assert set(rows) == {p["itemCd"], q["itemCd"]}
    assert sv["itemCd"] not in rows
    row_p, row_q = rows[p["itemCd"]], rows[q["itemCd"]]
    assert dec(row_p["onhandQty"]) == P_ONHAND
    assert dec(row_p["openSoQty"]) == P_OPEN_SO
    assert dec(row_p["openPoQty"]) == P_OPEN_PO
    assert dec(row_p["offsetRopQty"]) == P_BASE
    assert dec(row_p["estimatedPoQty"]) == P_RECOMMENDED
    assert dec(row_q["onhandQty"]) == Q_ONHAND
    assert dec(row_q["offsetRopQty"]) == Q_BASE
    assert dec(row_q["estimatedPoQty"]) == Q_RECOMMENDED

    # 2. Offset 5: the base quantity rounds up to a whole number (not 115.5 or 52.5)
    rows = _sources(api, prefix, OFFSET_5)
    row_p, row_q = rows[p["itemCd"]], rows[q["itemCd"]]
    assert dec(row_p["offsetRopQty"]) == P_BASE_OFFSET_5
    assert dec(row_p["estimatedPoQty"]) == P_RECOMMENDED_OFFSET_5
    assert dec(row_q["offsetRopQty"]) == Q_BASE_OFFSET_5
    assert dec(row_q["estimatedPoQty"]) == Q_RECOMMENDED_OFFSET_5

    # 3. Order the recommended 22 of P: one draft purchase order
    created = expect(_order(api, vendor["id"], p["id"], ORDER_P_QTY), 201)
    assert created["poNo"]
    lines = _po_lines(db, created["id"])
    assert len(lines) == 1
    item_id, po_qty, status = lines[0]
    assert item_id == p["id"]
    assert dec(po_qty) == ORDER_P_QTY
    assert status == DRAFT

    # 4. The new order counts as open: P recommends nothing more
    row_p = _sources(api, prefix, 0)[p["itemCd"]]
    assert dec(row_p["openPoQty"]) == P_OPEN_PO_AFTER_ORDER
    assert dec(row_p["estimatedPoQty"]) == P_RECOMMENDED_AFTER_ORDER


def test_simulation_order_qty_zero_is_refused(api, db, error_lang, run_id, vendor, base_codes):
    q = create_item(api, f"{_prefix(run_id)}Q", base_codes["ITEM_CLASS"][0], "INVENTORY", reorderPoint=Q_REORDER_POINT)

    # 5. Order qty 0 is refused and no purchase order is made
    expect_problem(_order(error_lang, vendor["id"], q["id"], ORDER_ZERO_QTY), 422, "MM-E-507")
    assert _purchase_orders(db, vendor["id"]) == 0
