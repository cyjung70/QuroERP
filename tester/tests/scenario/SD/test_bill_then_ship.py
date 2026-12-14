"""SD bill before shipping (BILL_THEN_SHIP): the invoice moves stock to consignment, shipments import invoice lines,
unshipped qty is cancelled with a Credit Memo and the cancellation is undone.

Scenario SD-TS-020 (tester/docs/scenarios/SD/). No country marker: tax code NONE and whole prices give the same results
on a US and a KR test DB. Each run makes its own item, so other tests' stock does not mix in. Negative stock mode DENY:
the negative_stock_mode fixture changes company-wide state, so the test is serial. On-hand per warehouse, TR and DN
movements, stk_val, shipped_qty, cancelled_qty, dn_qty and the Credit Memo are checked with SELECT on the test DB; data
changes go through the API. The consignment warehouse is the one coded CONSIGN (made at install, MM-BR-709).
"""

from __future__ import annotations

import datetime as dt
from collections.abc import Callable
from decimal import Decimal
from typing import Any

import httpx
import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    SALES_INVOICES,
    SHIPMENTS,
    WAREHOUSE_OPTIONS,
    create_order_shipment,
    create_sales_order,
    dec,
    delete_credit_memo,
    expect,
    expect_problem,
    get_credit_memo,
    get_sales_invoice,
    get_shipment,
    void_sales_invoice,
    void_shipment,
)

CONSIGNMENT_WAREHOUSE = "CONSIGN"
# The eight Credit Memo reasons in order (SD-BR-208): the cancellation gives one reason
ONE_REASON = [True, False, False, False, False, False, False, False]


# API calls of the bill-first flow -----------------------------------------------------------------------------------


def _open_order_lines(api: ApiClient, customer_id: int, currency_code: str) -> list[dict[str, Any]]:
    """BILL_THEN_SHIP order lines of the customer left to bill (invoice 'import orders', SD-BR-141)."""
    params = {"customerId": customer_id, "currencyCode": currency_code}
    return expect(api.get(f"{SALES_INVOICES}/open-order-lines", params=params), 200)


def _create_bill_first_invoice(
    api: ApiClient, customer_id: int, dn_dt: dt.date, warehouse: int, lines: list[tuple[dict[str, Any], int]]
) -> httpx.Response:
    """POST a sales invoice of BILL_THEN_SHIP order lines. Lines are (open order line as read, qty to bill)."""
    request = {
        "customerId": customer_id,
        "dnDt": dn_dt.isoformat(),
        "warehouseId": warehouse,
        "lines": [
            {
                "itemId": line["itemId"],
                "dnQty": qty,
                "salesOrderLineId": line["salesOrderLineId"],
                "warehouseId": warehouse,
            }
            for line, qty in lines
        ],
    }
    return api.post(SALES_INVOICES, json=request)


def _unshipped_invoice_lines(api: ApiClient, customer_id: int) -> list[dict[str, Any]]:
    """BILL_THEN_SHIP invoice lines of the customer left to ship (shipment 'import invoices', SD-BR-175)."""
    return expect(api.get(f"{SHIPMENTS}/unshipped-invoice-lines", params={"customerId": customer_id}), 200)


def _create_invoice_shipment(
    api: ApiClient, customer_id: int, ship_dt: dt.date, warehouse: int, lines: list[tuple[dict[str, Any], int]]
) -> httpx.Response:
    """POST a shipment of BILL_THEN_SHIP invoice lines (unshipped line as read, qty), shipped from consignment."""
    request = {
        "customerId": customer_id,
        "shipDt": ship_dt.isoformat(),
        "warehouseId": warehouse,
        "lines": [
            {"itemId": line["itemId"], "shipQty": qty, "salesInvoiceLineId": line["salesInvoiceLineId"]}
            for line, qty in lines
        ],
    }
    return api.post(SHIPMENTS, json=request)


def _cancel_unshipped(
    api: ApiClient, invoice: dict[str, Any], cancel_dt: dt.date, lines: list[tuple[int, int]], reasons: list[bool]
) -> httpx.Response:
    """POST an unshipped cancellation (SD-BR-145). Lines are (invoice line ID, qty to cancel)."""
    request = {
        "cancelDt": cancel_dt.isoformat(),
        "reasons": reasons,
        "lines": [{"salesInvoiceLineId": line_id, "qty": qty} for line_id, qty in lines],
        "updatedAt": invoice["updatedAt"],
    }
    return api.post(f"{SALES_INVOICES}/{invoice['id']}/cancel-unshipped", json=request)


def _undo_cancellation(api: ApiClient, invoice: dict[str, Any], credit_memo_id: int) -> httpx.Response:
    """DELETE the cancellation of the invoice that made the Credit Memo (SD-BR-146), with the invoice's updatedAt."""
    return api.delete(
        f"{SALES_INVOICES}/{invoice['id']}/cancellations/{credit_memo_id}",
        params={"updatedAt": invoice["updatedAt"]},
    )


# DB reads ------------------------------------------------------------------------------------------------------------


def _rows(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any]:
    rows = _rows(db, sql, *params)
    assert len(rows) == 1, sql
    return rows[0]


def _consignment_id(db: psycopg.Connection, main_warehouse_id: int) -> int:
    """The warehouse coded CONSIGN of the company the default warehouse belongs to."""
    row = _one(
        db,
        "SELECT w.id FROM bc_warehouse w JOIN bc_warehouse m ON m.company_id = w.company_id"
        " WHERE m.id = %s AND w.warehouse_code = %s",
        main_warehouse_id,
        CONSIGNMENT_WAREHOUSE,
    )
    return row["id"]


def _onhand(db: psycopg.Connection, item_id: int, warehouse_id: int) -> Decimal:
    """On-hand qty of the item in the warehouse over its Location and Lot rows."""
    row = _one(
        db,
        "SELECT coalesce(sum(onhand_qty), 0) AS qty FROM mm_onhand WHERE item_id = %s AND warehouse_id = %s",
        item_id,
        warehouse_id,
    )
    return row["qty"]


def _stock_value(db: psycopg.Connection, item_id: int) -> Decimal:
    return _one(db, "SELECT stk_val FROM bc_item WHERE id = %s", item_id)["stk_val"]


def _moves_after(db: psycopg.Connection, item_id: int, last_id: int) -> list[dict[str, Any]]:
    """Stock movements of the item written after the movement last_id, oldest first."""
    return _rows(
        db,
        "SELECT id, mov_type, warehouse_id, qty, amount, ref_key FROM mm_goods_movement"
        " WHERE item_id = %s AND id > %s ORDER BY id",
        item_id,
        last_id,
    )


def _last_move_id(db: psycopg.Connection, item_id: int) -> int:
    row = _one(db, "SELECT coalesce(max(id), 0) AS id FROM mm_goods_movement WHERE item_id = %s", item_id)
    return row["id"]


def _by_warehouse(moves: list[dict[str, Any]]) -> dict[int, Decimal]:
    return {m["warehouse_id"]: m["qty"] for m in moves}


def _so_line_db(db: psycopg.Connection, so_line_id: int) -> dict[str, Any]:
    return _one(db, "SELECT ship_qty, dn_qty FROM sd_sales_order_line WHERE id = %s", so_line_id)


def _invoice_line_db(db: psycopg.Connection, line_id: int) -> dict[str, Any]:
    return _one(db, "SELECT shipped_qty, cancelled_qty FROM sd_sales_invoice_line WHERE id = %s", line_id)


def _invoice_db(db: psycopg.Connection, invoice_id: int) -> dict[str, Any] | None:
    rows = _rows(
        db, "SELECT type, status, billing_flow, tot_dn_amt, bal_amt FROM sd_sales_invoice WHERE id = %s", invoice_id
    )
    return rows[0] if rows else None


def _documents_of(db: psycopg.Connection, customer_id: int, doc_type: str) -> list[dict[str, Any]]:
    return _rows(
        db, "SELECT id FROM sd_sales_invoice WHERE customer_id = %s AND type = %s ORDER BY id", customer_id, doc_type
    )


def _shipments_of(db: psycopg.Connection, customer_id: int) -> list[dict[str, Any]]:
    return _rows(db, "SELECT id FROM sd_shipment WHERE customer_id = %s", customer_id)


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("SD-TS-020")
@pytest.mark.br("SD-BR-141")
@pytest.mark.br("SD-BR-142")
@pytest.mark.br("SD-BR-143")
@pytest.mark.br("SD-BR-144")
@pytest.mark.br("SD-BR-145")
@pytest.mark.br("SD-BR-146")
@pytest.mark.br("SD-BR-203")
@pytest.mark.br("SD-BR-174")
@pytest.mark.br("SD-BR-175")
@pytest.mark.br("SD-BR-176")
@pytest.mark.br("SD-BR-177")
@pytest.mark.br("MM-BR-709")
@pytest.mark.br("MM-BR-710")
@pytest.mark.br("MM-BR-711")
@pytest.mark.parametrize("negative_stock_mode", ["DENY"], indirect=True)
def test_bill_then_ship_consignment_shipment_and_unshipped_cancellation(
    api,
    db,
    error_lang,
    negative_stock_mode,
    sd,
    customer,
    new_item: Callable[[str, str], dict[str, Any]],
    receive: Callable[..., dict[str, Any]],
):
    main = sd.main_warehouse_id
    consign = _consignment_id(db, main)
    cust_id = customer["id"]
    item = new_item("I", "INVENTORY")
    item_id = item["id"]
    receive((item_id, 10, 5))
    assert _onhand(db, item_id, main) == 10
    assert _stock_value(db, item_id) == 50
    so3 = expect(
        create_sales_order(api, cust_id, sd.today, [(item_id, 6, 30)], sd.no_tax_id, billingFlow="BILL_THEN_SHIP"),
        201,
    )
    so3_line_id = so3["lines"][0]["id"]
    currency = so3["currencyCode"]

    # 1. The order line is left to bill whole at its price
    open_lines = [line for line in _open_order_lines(api, cust_id, currency) if line["salesOrderId"] == so3["id"]]
    assert len(open_lines) == 1
    so3_open = open_lines[0]
    assert so3_open["salesOrderLineId"] == so3_line_id
    assert dec(so3_open["remainingQty"]) == 6
    assert dec(so3_open["soPrc"]) == 30
    assert dec(so3_open["sellableQty"]) == 10

    # 2. 7 is more than the 6 left to bill
    r = _create_bill_first_invoice(error_lang, cust_id, sd.today, main, [(so3_open, 7)])
    expect_problem(r, 422, "SD-E-141")
    assert _documents_of(db, cust_id, "IV") == []
    assert _so_line_db(db, so3_line_id)["dn_qty"] == 0

    # 3. Bill 6: the stock moves from W to consignment at the same value, nothing is shipped yet
    last = _last_move_id(db, item_id)
    iv = expect(_create_bill_first_invoice(api, cust_id, sd.today, main, [(so3_open, 6)]), 201)
    assert dec(iv["totDnAmt"]) == 180
    assert dec(iv["balAmt"]) == 180
    assert iv["billingFlow"] == "BILL_THEN_SHIP"
    iv_line_id = iv["lines"][0]["id"]
    stored_iv = _invoice_db(db, iv["id"])
    assert stored_iv is not None
    assert stored_iv["billing_flow"] == "BILL_THEN_SHIP"
    transfers = _moves_after(db, item_id, last)
    assert [m["mov_type"] for m in transfers] == ["TR", "TR"]
    assert _by_warehouse(transfers) == {main: -6, consign: 6}
    by_wh = {m["warehouse_id"]: m for m in transfers}
    assert by_wh[consign]["amount"] == -by_wh[main]["amount"]
    assert _onhand(db, item_id, main) == 4
    assert _onhand(db, item_id, consign) == 6
    assert _stock_value(db, item_id) == 50
    assert _so_line_db(db, so3_line_id)["dn_qty"] == 6
    stored = _invoice_line_db(db, iv_line_id)
    assert (stored["shipped_qty"], stored["cancelled_qty"]) == (0, 0)

    # MM-BR-711: sellable stock leaves out the 6 in consignment (read on a second bill-first order line of item I)
    so4 = expect(
        create_sales_order(api, cust_id, sd.today, [(item_id, 1, 30)], sd.no_tax_id, billingFlow="BILL_THEN_SHIP"),
        201,
    )
    so4_open = [line for line in _open_order_lines(api, cust_id, currency) if line["salesOrderId"] == so4["id"]]
    assert [dec(line["sellableQty"]) for line in so4_open] == [4]

    # 4. Users cannot pick the consignment warehouse (MM-BR-710)
    options = expect(api.get(WAREHOUSE_OPTIONS), 200)
    assert CONSIGNMENT_WAREHOUSE not in [row["warehouseCode"] for row in options]
    assert consign not in [row["id"] for row in options]

    # 5. A bill-first order line ships only from its invoice
    last = _last_move_id(db, item_id)
    r = create_order_shipment(error_lang, cust_id, sd.today, main, [(so3["lines"][0], 1)])
    expect_problem(r, 422, "SD-E-174")
    assert _shipments_of(db, cust_id) == []
    assert _moves_after(db, item_id, last) == []

    # 6. The invoice line is left to ship whole
    unshipped = [line for line in _unshipped_invoice_lines(api, cust_id) if line["salesInvoiceId"] == iv["id"]]
    assert [line["salesInvoiceLineId"] for line in unshipped] == [iv_line_id]
    assert dec(unshipped[0]["unshippedQty"]) == 6

    # 7. Ship 4 from the invoice: issued from consignment, no new invoice
    sh1 = expect(_create_invoice_shipment(api, cust_id, sd.today, main, [(unshipped[0], 4)]), 201)
    assert sh1["status"] == "BL"
    assert sh1["salesInvoiceNo"] is None
    stored = _one(db, "SELECT billing_flow, status FROM sd_shipment WHERE id = %s", sh1["id"])
    assert (stored["billing_flow"], stored["status"]) == ("BILL_THEN_SHIP", "BL")
    sh1_lines = _rows(
        db,
        "SELECT warehouse_id, sales_invoice_line_id, ship_qty, billed_qty FROM sd_shipment_line"
        " WHERE shipment_id = %s ORDER BY seq",
        sh1["id"],
    )
    assert [(r["warehouse_id"], r["sales_invoice_line_id"], r["billed_qty"]) for r in sh1_lines] == [
        (consign, iv_line_id, 4)
    ]
    issues = [m for m in _moves_after(db, item_id, last) if m["ref_key"] == sh1["shipNo"]]
    assert [(m["mov_type"], m["warehouse_id"], m["qty"], m["amount"]) for m in issues] == [("DN", consign, -4, -20)]
    assert _documents_of(db, cust_id, "IV") == [{"id": iv["id"]}]
    assert _invoice_line_db(db, iv_line_id)["shipped_qty"] == 4
    assert _so_line_db(db, so3_line_id)["ship_qty"] == 4
    assert _onhand(db, item_id, consign) == 2
    assert _stock_value(db, item_id) == 30

    # 8. A bill-first invoice with a shipment cannot be voided
    iv = get_sales_invoice(api, iv["id"])
    r = void_sales_invoice(error_lang, iv)
    expect_problem(r, 422, "SD-E-144")
    assert _invoice_db(db, iv["id"]) == stored_iv

    # 9. 3 is more than the 2 left unshipped
    last = _last_move_id(db, item_id)
    r = _cancel_unshipped(error_lang, iv, sd.today, [(iv_line_id, 3)], ONE_REASON)
    expect_problem(r, 422, "SD-E-145")
    assert _invoice_line_db(db, iv_line_id)["cancelled_qty"] == 0
    assert _documents_of(db, cust_id, "CM") == []
    assert _moves_after(db, item_id, last) == []

    # 10. Cancel the 2 left: a Credit Memo of the line, the stock back from consignment to W
    result = expect(_cancel_unshipped(api, iv, sd.today, [(iv_line_id, 2)], ONE_REASON), 201)
    cm_id = result["creditMemoId"]
    assert result["cmNo"]
    assert _documents_of(db, cust_id, "CM") == [{"id": cm_id}]
    cm = get_credit_memo(api, cm_id)
    assert cm["dnNo"] == result["cmNo"]
    assert [(line["itemId"], dec(line["dnQty"]), dec(line["dnPrc"])) for line in cm["lines"]] == [(item_id, 2, 30)]
    assert dec(cm["totDnAmt"]) == 60
    cm_lines = _rows(
        db,
        "SELECT item_id, dn_qty, dn_amt, cancelled_invoice_line_id FROM sd_sales_invoice_line"
        " WHERE sales_invoice_id = %s ORDER BY seq",
        cm_id,
    )
    # A Credit Memo is stored negative and shown positive (SD-BR-201)
    assert [(r["item_id"], r["dn_qty"], r["dn_amt"], r["cancelled_invoice_line_id"]) for r in cm_lines] == [
        (item_id, -2, -60, iv_line_id)
    ]
    moves = _moves_after(db, item_id, last)
    assert [m["mov_type"] for m in moves] == ["TR", "TR"]
    assert {m["ref_key"] for m in moves} == {result["cmNo"]}
    assert _by_warehouse(moves) == {consign: -2, main: 2}
    assert _onhand(db, item_id, consign) == 0
    assert _onhand(db, item_id, main) == 6
    assert _invoice_line_db(db, iv_line_id)["cancelled_qty"] == 2
    assert _so_line_db(db, so3_line_id)["dn_qty"] == 4

    # 11. The Credit Memo of a cancellation is not deleted on its own
    stored_cm = _invoice_db(db, cm_id)
    r = delete_credit_memo(error_lang, cm)
    expect_problem(r, 422, "SD-E-203")
    assert _invoice_db(db, cm_id) == stored_cm

    # 12. Undo the cancellation: the Credit Memo goes and the stock moves back to consignment
    last = _last_move_id(db, item_id)
    iv = get_sales_invoice(api, iv["id"])
    expect(_undo_cancellation(api, iv, cm_id), 204)
    assert _invoice_db(db, cm_id) is None
    assert _documents_of(db, cust_id, "CM") == []
    moves = _moves_after(db, item_id, last)
    assert [m["mov_type"] for m in moves] == ["TR", "TR"]
    assert _by_warehouse(moves) == {main: -2, consign: 2}
    assert _onhand(db, item_id, consign) == 2
    assert _onhand(db, item_id, main) == 4
    assert _invoice_line_db(db, iv_line_id)["cancelled_qty"] == 0
    assert _so_line_db(db, so3_line_id)["dn_qty"] == 6

    # 13. Void SH1: the issue is reversed into consignment and the invoice line is unshipped again
    last = _last_move_id(db, item_id)
    expect(void_shipment(api, get_shipment(api, sh1["id"])), 200)
    assert _one(db, "SELECT status FROM sd_shipment WHERE id = %s", sh1["id"])["status"] == "VO"
    moves = _moves_after(db, item_id, last)
    assert [(m["mov_type"], m["warehouse_id"], m["qty"]) for m in moves] == [("DN", consign, 4)]
    assert _onhand(db, item_id, consign) == 6
    assert _invoice_line_db(db, iv_line_id)["shipped_qty"] == 0
    assert _so_line_db(db, so3_line_id)["ship_qty"] == 0
    assert _stock_value(db, item_id) == 50
