"""SD billing flows per order: bill with the shipment, bill shipments together later, and bill before shipping.

Scenario SD-TS-015 (tester/docs/scenarios/SD/). No country marker: tax code NONE and whole prices give the same results
on a US and a KR test DB. Serial: steps 12-14 change the company default billing flow of new customers, which the
billing_mode fixture puts back to SHIP_AND_BILL after the test, also when it fails. Quantities and statuses are checked
with SELECT on the test DB; data changes go through the API.

The company setting is the default billing flow (PUT /api/bc/company defaultBillingFlow, BC-BR-316): SHIP_AND_BILL for
the scenario's WITH_SHIPMENT and SHIP_THEN_BILL for SEPARATE.
"""

from __future__ import annotations

import re
from collections.abc import Callable
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.data import (
    SALES_ORDERS,
    SHIPMENTS,
    create_customer,
    create_direct_invoice,
    create_order_shipment,
    create_sales_order,
    create_shipment_invoice,
    dec,
    expect,
    expect_problem,
    get_sales_invoice,
    get_sales_order,
    get_shipment,
    shipment_update_request,
    so_update_request,
    unbilled_shipment_lines,
    void_shipment,
)


def _rows(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any]:
    rows = _rows(db, sql, *params)
    assert len(rows) == 1, sql
    return rows[0]


def _onhand(db: psycopg.Connection, item_id: int, warehouse_id: int) -> Decimal:
    """On-hand qty of the item in the warehouse over its Location and Lot rows."""
    row = _one(
        db,
        "SELECT coalesce(sum(onhand_qty), 0) AS qty FROM mm_onhand WHERE item_id = %s AND warehouse_id = %s",
        item_id,
        warehouse_id,
    )
    return row["qty"]


def _item_moves(db: psycopg.Connection, item_id: int) -> list[dict[str, Any]]:
    return _rows(db, "SELECT id, mov_type, qty, ref_key FROM mm_goods_movement WHERE item_id = %s ORDER BY id", item_id)


def _shipment_db(db: psycopg.Connection, shipment_id: int) -> dict[str, Any]:
    return _one(db, "SELECT billing_flow, status, sales_invoice_id FROM sd_shipment WHERE id = %s", shipment_id)


def _shipment_lines_db(db: psycopg.Connection, shipment_id: int) -> list[dict[str, Any]]:
    return _rows(
        db, "SELECT id, ship_qty, billed_qty FROM sd_shipment_line WHERE shipment_id = %s ORDER BY seq", shipment_id
    )


def _order_db(db: psycopg.Connection, so_id: int) -> dict[str, Any]:
    return _one(db, "SELECT billing_flow, status FROM sd_sales_order WHERE id = %s", so_id)


def _so_line_db(db: psycopg.Connection, so_line_id: int) -> dict[str, Any]:
    return _one(db, "SELECT so_qty, ship_qty, dn_qty FROM sd_sales_order_line WHERE id = %s", so_line_id)


def _invoices_db(db: psycopg.Connection, customer_id: int) -> list[dict[str, Any]]:
    return _rows(
        db, "SELECT id, status, tot_dn_amt FROM sd_sales_invoice WHERE customer_id = %s ORDER BY id", customer_id
    )


def _invoice_lines_db(db: psycopg.Connection, invoice_id: int) -> list[dict[str, Any]]:
    return _rows(
        db,
        "SELECT dn_qty, shipment_line_id FROM sd_sales_invoice_line WHERE sales_invoice_id = %s ORDER BY seq",
        invoice_id,
    )


def _company_flow_db(db: psycopg.Connection, company_code: str) -> str:
    row = _one(db, "SELECT default_billing_flow FROM bc_company WHERE company_code = %s", company_code)
    return row["default_billing_flow"]


def _customer_flow_db(db: psycopg.Connection, customer_id: int) -> str:
    return _one(db, "SELECT billing_flow FROM bc_customer WHERE id = %s", customer_id)["billing_flow"]


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("SD-TS-015")
@pytest.mark.br("BC-BR-316")
@pytest.mark.br("SD-BR-012")
@pytest.mark.br("SD-BR-035")
@pytest.mark.br("SD-BR-102")
@pytest.mark.br("SD-BR-108")
@pytest.mark.br("SD-BR-113")
@pytest.mark.br("SD-BR-115")
@pytest.mark.br("SD-BR-116")
@pytest.mark.br("SD-BR-162")
@pytest.mark.br("SD-BR-163")
@pytest.mark.br("SD-BR-165")
@pytest.mark.br("SD-BR-166")
@pytest.mark.br("SD-BR-167")
@pytest.mark.br("SD-BR-168")
@pytest.mark.br("SD-BR-169")
@pytest.mark.br("SD-BR-174")
@pytest.mark.br("SD-BR-335")
def test_billing_flows_ship_and_bill_ship_then_bill_and_bill_then_ship_block(
    api,
    db,
    error_lang,
    billing_mode: Callable[[str], Any],
    sd,
    data_key,
    customer,
    new_item,
    receive,
):
    main = sd.main_warehouse_id
    cust_id = customer["id"]
    assert customer["billingFlow"] == "SHIP_AND_BILL"
    item = new_item("I", "INVENTORY")
    item_id = item["id"]
    receive((item_id, 30, 5))
    assert _onhand(db, item_id, main) == 30
    so1 = expect(create_sales_order(api, cust_id, sd.today, [(item_id, 10, 30)], sd.no_tax_id), 201)
    assert so1["billingFlow"] == "SHIP_AND_BILL"
    so2 = expect(
        create_sales_order(api, cust_id, sd.today, [(item_id, 2, 30)], sd.no_tax_id, billingFlow="BILL_THEN_SHIP"),
        201,
    )
    assert _order_db(db, so2["id"])["billing_flow"] == "BILL_THEN_SHIP"
    so1_line = so1["lines"][0]

    # 1. SHIP_AND_BILL: the shipment makes its invoice in the same save
    h1 = expect(create_order_shipment(api, cust_id, sd.today, main, [(so1_line, 4)]), 201)
    assert re.fullmatch(r"SH\d{7}", h1["shipNo"]), h1["shipNo"]
    assert h1["salesInvoiceNo"] is not None
    stored = _shipment_db(db, h1["id"])
    assert stored["billing_flow"] == "SHIP_AND_BILL"
    assert stored["status"] == "BL"
    assert stored["sales_invoice_id"] == h1["salesInvoiceId"]
    h1_lines = _shipment_lines_db(db, h1["id"])
    assert [(r["ship_qty"], r["billed_qty"]) for r in h1_lines] == [(4, 4)]
    issues = [m for m in _item_moves(db, item_id) if m["ref_key"] == h1["shipNo"]]
    assert [(m["mov_type"], m["qty"]) for m in issues] == [("DN", -4)]
    assert _onhand(db, item_id, main) == 26
    invoices = _invoices_db(db, cust_id)
    assert [r["id"] for r in invoices] == [h1["salesInvoiceId"]]
    assert invoices[0]["tot_dn_amt"] == 120
    assert [r["shipment_line_id"] for r in _invoice_lines_db(db, h1["salesInvoiceId"])] == [h1_lines[0]["id"]]
    stored = _so_line_db(db, so1_line["id"])
    assert (stored["ship_qty"], stored["dn_qty"]) == (4, 4)
    assert _order_db(db, so1["id"])["status"] == "RE"

    # 2. A partly shipped (RE) order cannot be edited at all, so its billing flow does not change
    so1 = get_sales_order(api, so1["id"])
    r = error_lang.put(f"{SALES_ORDERS}/{so1['id']}", json=so_update_request(so1, billingFlow="SHIP_THEN_BILL"))
    expect_problem(r, 422, "SD-E-003")
    assert _order_db(db, so1["id"])["billing_flow"] == "SHIP_AND_BILL"

    # 3. Void the shipment: stock back, shipment and its invoice void, the order open again
    expect(void_shipment(api, get_shipment(api, h1["id"])), 200)
    assert _onhand(db, item_id, main) == 30
    assert _shipment_db(db, h1["id"])["status"] == "VO"
    assert _one(db, "SELECT status FROM sd_sales_invoice WHERE id = %s", h1["salesInvoiceId"])["status"] == "VO"
    stored = _so_line_db(db, so1_line["id"])
    assert (stored["ship_qty"], stored["dn_qty"]) == (0, 0)
    assert _order_db(db, so1["id"])["status"] == "SO"

    # 4. With only void documents left the order's billing flow can change
    so1 = get_sales_order(api, so1["id"])
    expect(api.put(f"{SALES_ORDERS}/{so1['id']}", json=so_update_request(so1, billingFlow="SHIP_THEN_BILL")), 200)
    assert _order_db(db, so1["id"])["billing_flow"] == "SHIP_THEN_BILL"
    so1 = get_sales_order(api, so1["id"])
    so1_line = so1["lines"][0]

    # 5. SHIP_THEN_BILL: two shipments without invoices ship the whole order
    invoice_count = len(_invoices_db(db, cust_id))
    sh_a = expect(create_order_shipment(api, cust_id, sd.today, main, [(so1_line, 3)]), 201)
    sh_b = expect(create_order_shipment(api, cust_id, sd.today, main, [(so1_line, 7)]), 201)
    for shipment in (sh_a, sh_b):
        assert shipment["salesInvoiceNo"] is None
        assert shipment["salesInvoiceId"] is None
        stored = _shipment_db(db, shipment["id"])
        assert stored["billing_flow"] == "SHIP_THEN_BILL"
        assert stored["status"] == "OP"
        assert stored["sales_invoice_id"] is None
    assert _onhand(db, item_id, main) == 20
    assert len(_invoices_db(db, cust_id)) == invoice_count
    stored = _so_line_db(db, so1_line["id"])
    assert (stored["ship_qty"], stored["dn_qty"]) == (10, 0)
    assert _order_db(db, so1["id"])["status"] == "CL"

    # 6. A stock item is billed only through a shipment, not on a direct line
    r = create_direct_invoice(error_lang, cust_id, sd.today, [(item_id, 1, 30)], sd.no_tax_id)
    expect_problem(r, 422, "SD-E-116")
    assert len(_invoices_db(db, cust_id)) == invoice_count

    # 7. The two shipment lines are left to bill
    unbilled = unbilled_shipment_lines(api, cust_id, so1["currencyCode"])
    by_shipment = {line["shipmentId"]: line for line in unbilled}
    assert set(by_shipment) == {sh_a["id"], sh_b["id"]}
    assert dec(by_shipment[sh_a["id"]]["unbilledQty"]) == 3
    assert dec(by_shipment[sh_b["id"]]["unbilledQty"]) == 7
    line_a, line_b = by_shipment[sh_a["id"]], by_shipment[sh_b["id"]]

    # 8. One invoice bills SH-A whole and 5 of SH-B, with no new stock movement
    moves = len(_item_moves(db, item_id))
    d1 = expect(create_shipment_invoice(api, cust_id, sd.today, [(line_a, 3), (line_b, 5)]), 201)
    assert dec(get_sales_invoice(api, d1["id"])["totDnAmt"]) == 240
    assert sorted(r["shipment_line_id"] for r in _invoice_lines_db(db, d1["id"])) == sorted(
        [line_a["shipmentLineId"], line_b["shipmentLineId"]]
    )
    assert _shipment_db(db, sh_a["id"])["status"] == "BL"
    assert _shipment_db(db, sh_b["id"])["status"] == "PB"
    assert [r["billed_qty"] for r in _shipment_lines_db(db, sh_a["id"])] == [3]
    assert [r["billed_qty"] for r in _shipment_lines_db(db, sh_b["id"])] == [5]
    assert _so_line_db(db, so1_line["id"])["dn_qty"] == 8
    assert len(_item_moves(db, item_id)) == moves

    # 9. A billed SHIP_THEN_BILL line cannot be deleted
    shipment_a = get_shipment(api, sh_a["id"])
    r = api.put(f"{SHIPMENTS}/{sh_a['id']}", json=shipment_update_request(shipment_a, lines=[]))
    expect_problem(r, 422, "SD-E-168")
    assert [(r["ship_qty"], r["billed_qty"]) for r in _shipment_lines_db(db, sh_a["id"])] == [(3, 3)]
    assert _shipment_db(db, sh_a["id"])["status"] == "BL"

    # 10. Bill the 2 left on SH-B
    unbilled = unbilled_shipment_lines(api, cust_id, so1["currencyCode"])
    assert [(line["shipmentId"], dec(line["unbilledQty"])) for line in unbilled] == [(sh_b["id"], 2)]
    d2 = expect(create_shipment_invoice(api, cust_id, sd.today, [(unbilled[0], 2)]), 201)
    assert dec(get_sales_invoice(api, d2["id"])["totDnAmt"]) == 60
    assert _shipment_db(db, sh_b["id"])["status"] == "BL"
    assert _so_line_db(db, so1_line["id"])["dn_qty"] == 10
    assert unbilled_shipment_lines(api, cust_id, so1["currencyCode"]) == []

    # 11. A BILL_THEN_SHIP order line ships only from its invoice
    moves = len(_item_moves(db, item_id))
    r = create_order_shipment(error_lang, cust_id, sd.today, main, [(so2["lines"][0], 2)])
    expect_problem(r, 422, "SD-E-174")
    assert _rows(db, "SELECT 1 FROM sd_shipment_line WHERE sales_order_line_id = %s", so2["lines"][0]["id"]) == []
    assert len(_item_moves(db, item_id)) == moves
    assert _onhand(db, item_id, main) == 20

    # 12. The company default changes; customers, orders and shipments keep their own flow
    company = expect(billing_mode("SHIP_THEN_BILL"), 200)
    assert company["defaultBillingFlow"] == "SHIP_THEN_BILL"
    assert _company_flow_db(db, company["companyCode"]) == "SHIP_THEN_BILL"
    assert _customer_flow_db(db, cust_id) == "SHIP_AND_BILL"
    assert _order_db(db, so1["id"])["billing_flow"] == "SHIP_THEN_BILL"
    assert _order_db(db, so2["id"])["billing_flow"] == "BILL_THEN_SHIP"
    assert _shipment_db(db, h1["id"])["billing_flow"] == "SHIP_AND_BILL"

    # 13. A new customer without a billing flow takes the company default
    c2 = create_customer(api, f"{data_key}C2", sd.no_tax_id)
    assert c2["billingFlow"] == "SHIP_THEN_BILL"
    assert _customer_flow_db(db, c2["id"]) == "SHIP_THEN_BILL"

    # 14. Back to SHIP_AND_BILL
    company = expect(billing_mode("SHIP_AND_BILL"), 200)
    assert company["defaultBillingFlow"] == "SHIP_AND_BILL"
    assert _company_flow_db(db, company["companyCode"]) == "SHIP_AND_BILL"
