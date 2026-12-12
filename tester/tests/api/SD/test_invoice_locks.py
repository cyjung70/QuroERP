"""SD-TS-002: a shipment above the order line's remaining qty is refused, and after a shipment the order, the shipment
and the invoice it made cannot be changed (or the order deleted).

Not serial: it changes no company-wide setting. No country marker: tax code NONE and whole prices. Errors are checked in
ko and en (error_lang) by code and args. DB checks are SELECT only.
"""

from __future__ import annotations

from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    SALES_INVOICES,
    SALES_ORDERS,
    SHIPMENTS,
    company_today,
    create_customer,
    create_goods_receipt,
    create_order_shipment,
    create_sales_order,
    create_stock_item,
    create_vendor,
    dec,
    expect,
    expect_problem,
    get_sales_invoice,
    get_sales_order,
    get_shipment,
    invoice_update_request,
    receipt_line,
    shipment_update_request,
    so_update_request,
    tax_code_id,
    unique_key,
    warehouse_id,
)


def _rows(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any] | None:
    rows = _rows(db, sql, *params)
    return rows[0] if rows else None


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


@pytest.fixture
def order(api: ApiClient, run_id: str, base_codes: dict[str, list[str]]) -> dict[str, Any]:
    """Item I with 20 received at 5, customer C and sales order S: one line of I, 10 x 30 (SD-TS-002 "사전 데이터")."""
    key = unique_key(run_id)
    today = company_today(api)
    no_tax = tax_code_id(api)
    main = warehouse_id(api)
    vendor = create_vendor(api, f"{key}V", no_tax)
    item = create_stock_item(api, f"{key}I", base_codes["ITEM_CLASS"][0])
    customer = create_customer(api, f"{key}C", no_tax)
    expect(create_goods_receipt(api, vendor["id"], today, main, [receipt_line(item["id"], 20, 5, main)]), 201)
    so = expect(create_sales_order(api, customer["id"], today, [(item["id"], 10, 30)], no_tax), 201)
    return {"today": today, "main": main, "item": item, "customer": customer, "so": so}


@pytest.mark.api
@pytest.mark.ts("SD-TS-002")
@pytest.mark.br("SD-BR-003")
@pytest.mark.br("SD-BR-012")
@pytest.mark.br("SD-BR-107")
@pytest.mark.br("SD-BR-136")
@pytest.mark.br("SD-BR-162")
@pytest.mark.br("SD-BR-171")
def test_over_remaining_shipment_and_changes_after_shipment_rejected(api, db, error_lang, order):
    today, main, item, customer, so = order["today"], order["main"], order["item"], order["customer"], order["so"]
    so_line = so["lines"][0]

    # 1. 11 is above the 10 left on the order line: no shipment, invoice or stock movement
    problem = expect_problem(
        create_order_shipment(error_lang, customer["id"], today, main, [(so_line, 11)]), 422, "SD-E-162"
    )
    so_no, seq, remaining = problem["args"]
    assert so_no == so["soNo"]
    assert seq == 1
    assert dec(remaining) == 10
    assert _count(db, "SELECT count(*) FROM sd_shipment WHERE customer_id = %s", customer["id"]) == 0
    assert _count(db, "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s", customer["id"]) == 0
    assert _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s AND mov_type = 'DN'", item["id"]) == 0

    # 2. Ship 4: shipment H with its invoice D
    h = expect(create_order_shipment(api, customer["id"], today, main, [(so_line, 4)]), 201)
    assert h["salesInvoiceId"] is not None
    assert _one(db, "SELECT ship_qty FROM sd_sales_order_line WHERE id = %s", so_line["id"])["ship_qty"] == 4
    assert _one(db, "SELECT status FROM sd_sales_order WHERE id = %s", so["id"])["status"] == "RE"

    # 3. 7 is above the 6 left
    problem = expect_problem(
        create_order_shipment(error_lang, customer["id"], today, main, [(so_line, 7)]), 422, "SD-E-162"
    )
    so_no, seq, remaining = problem["args"]
    assert so_no == so["soNo"]
    assert seq == 1
    assert dec(remaining) == 6
    assert _one(db, "SELECT ship_qty FROM sd_sales_order_line WHERE id = %s", so_line["id"])["ship_qty"] == 4

    # 4. A shipped order cannot be changed
    so = get_sales_order(api, so["id"])
    request = so_update_request(so)
    request["lines"][0]["soQty"] = 12
    expect_problem(error_lang.put(f"{SALES_ORDERS}/{so['id']}", json=request), 422, "SD-E-003")
    assert _one(db, "SELECT so_qty FROM sd_sales_order_line WHERE id = %s", so_line["id"])["so_qty"] == 10

    # 5. nor deleted
    r = error_lang.delete(f"{SALES_ORDERS}/{so['id']}", params={"updatedAt": so["updatedAt"]})
    expect_problem(r, 422, "SD-E-003")
    assert _one(db, "SELECT id FROM sd_sales_order WHERE id = %s", so["id"]) is not None

    # 6. A saved shipment line cannot be changed
    h = get_shipment(api, h["id"])
    request = shipment_update_request(h)
    request["lines"][0]["shipQty"] = 3
    expect_problem(error_lang.put(f"{SHIPMENTS}/{h['id']}", json=request), 422, "SD-E-107")
    lines = _rows(db, "SELECT ship_qty FROM sd_shipment_line WHERE shipment_id = %s", h["id"])
    assert [row["ship_qty"] for row in lines] == [4]
    moves = _rows(db, "SELECT qty FROM mm_goods_movement WHERE ref_key = %s", h["shipNo"])
    assert [row["qty"] for row in moves] == [-4]

    # 7. The line a shipment made cannot be deleted on its invoice
    d = get_sales_invoice(api, h["salesInvoiceId"])
    request = invoice_update_request(d, lines=[])
    expect_problem(error_lang.put(f"{SALES_INVOICES}/{d['id']}", json=request), 422, "SD-E-136")
    lines = _rows(db, "SELECT dn_qty FROM sd_sales_invoice_line WHERE sales_invoice_id = %s", d["id"])
    assert [row["dn_qty"] for row in lines] == [4]
