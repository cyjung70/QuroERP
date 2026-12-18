"""MM-TS-004: a purchase order with receipts and a receipt matched by a supplier invoice cannot be changed or deleted.

Not serial: it changes no company-wide setting. Errors are checked in ko and en (error_lang). DB checks are SELECT only.
"""

from __future__ import annotations

from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    GOODS_RECEIPTS,
    PURCHASE_ORDERS,
    approved_purchase_order,
    company_today,
    create_goods_receipt,
    create_stock_item,
    create_supplier_invoice,
    create_vendor,
    delete_goods_receipt,
    expect,
    expect_problem,
    get_goods_receipt,
    get_purchase_order,
    gr_update_request,
    po_update_request,
    receipt_line,
    tax_code_id,
    unique_key,
    warehouse_id,
)


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any] | None:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchone()


def _movement_count(db: psycopg.Connection, gr_no: str) -> int:
    with db.cursor() as cur:
        cur.execute("SELECT count(*) FROM mm_goods_movement WHERE ref_key = %s", (gr_no,))
        return cur.fetchone()[0]


@pytest.fixture
def locked_documents(api: ApiClient, run_id: str, base_codes: dict[str, list[str]]) -> dict[str, Any]:
    """Vendor V, item I, approved PO P (10 x 5) with receipt G of 3, direct receipt H (1 x 5) matched by invoice S."""
    key = unique_key(run_id)
    today = company_today(api)
    no_tax = tax_code_id(api)
    main = warehouse_id(api)
    vendor = create_vendor(api, f"{key}V", no_tax)
    item = create_stock_item(api, key, base_codes["ITEM_CLASS"][0])

    po = approved_purchase_order(api, vendor["id"], today, item["id"], 10, 5)
    g = expect(
        create_goods_receipt(
            api, vendor["id"], today, main, [receipt_line(item["id"], 3, 5, main, po["lines"][0]["id"])]
        ),
        201,
    )
    po = get_purchase_order(api, po["id"])
    assert po["status"] == "RE"

    h = expect(create_goods_receipt(api, vendor["id"], today, main, [receipt_line(item["id"], 1, 5, main)]), 201)
    # The vendor's invoice number is required (MM-BR-751)
    expect(create_supplier_invoice(api, vendor["id"], today, [(h["lines"][0]["id"], 1, 5)], ref_no=f"{key}S"), 201)
    h = get_goods_receipt(api, h["id"])
    return {"po": po, "g": g, "h": h}


@pytest.mark.api
@pytest.mark.country("US")
@pytest.mark.ts("MM-TS-004")
@pytest.mark.br("MM-BR-013")
@pytest.mark.br("MM-BR-104")
@pytest.mark.br("MM-BR-107")
@pytest.mark.br("MM-BR-757")
def test_change_or_delete_received_po_and_invoiced_receipt_rejected(api, db, error_lang, locked_documents):
    po, g, h = locked_documents["po"], locked_documents["g"], locked_documents["h"]
    po_line = po["lines"][0]

    # 1. A PO with receipts cannot be changed
    lines = po_update_request(po)["lines"]
    lines[0]["poQty"] = 20
    r = error_lang.put(f"{PURCHASE_ORDERS}/{po['id']}", json=po_update_request(po, lines=lines))
    expect_problem(r, 422, "MM-E-013")
    stored = _one(db, "SELECT po_qty FROM mm_purchase_order_line WHERE id = %s", po_line["id"])
    assert stored["po_qty"] == 10

    # 2. nor deleted
    r = error_lang.delete(f"{PURCHASE_ORDERS}/{po['id']}", params={"updatedAt": po["updatedAt"]})
    expect_problem(r, 422, "MM-E-013")
    assert _one(db, "SELECT id FROM mm_purchase_order WHERE id = %s", po["id"]) is not None

    # 3. A saved receipt line cannot be changed
    request = gr_update_request(g)
    request["lines"][0]["grQty"] = 2
    r = error_lang.put(f"{GOODS_RECEIPTS}/{g['id']}", json=request)
    expect_problem(r, 422, "MM-E-107")
    stored = _one(db, "SELECT gr_qty FROM mm_goods_receipt_line WHERE id = %s", g["lines"][0]["id"])
    assert stored["gr_qty"] == 3

    # 4. A receipt matched by a supplier invoice cannot be deleted, and no stock movement is added
    movements_before = _movement_count(db, h["grNo"])
    r = delete_goods_receipt(error_lang, h)
    expect_problem(r, 422, "MM-E-104")
    assert _one(db, "SELECT id FROM mm_goods_receipt WHERE id = %s", h["id"]) is not None
    assert _movement_count(db, h["grNo"]) == movements_before
    stored = _one(db, "SELECT invoiced_qty FROM mm_goods_receipt_line WHERE id = %s", h["lines"][0]["id"])
    assert stored["invoiced_qty"] == 1
