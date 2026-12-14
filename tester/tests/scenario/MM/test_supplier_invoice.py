"""MM supplier invoice: matching two receipts, the price difference question and price variance (PV), payment lock.

Scenario MM-TS-021 (tester/docs/scenarios/MM/MM-TS-021.md). Matched qty, PV movements and the item's stock value are
checked only with SELECT on the test DB; data changes go through the API. Each run makes a new item, so its cost is its
own.
"""

from __future__ import annotations

import re
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.data import (
    SUPPLIER_INVOICES,
    approved_purchase_order,
    code_in_use,
    create_ap_payment,
    create_goods_receipt,
    create_supplier_invoice,
    dec,
    delete_ap_payment,
    delete_goods_receipt,
    delete_supplier_invoice,
    expect,
    expect_problem,
    get_ap_payment,
    get_goods_receipt,
    get_supplier_invoice,
    open_receipt_lines,
    receipt_line,
    supplier_invoice_update_request,
)

# Prerequisite data of the scenario
PO_QTY = 10
PO_PRC = 10
G1_QTY = 6
G2_QTY = 4
INVOICE_PRC_G1 = 12
STOCK_VALUE_BEFORE = Decimal(100)

# Expected results (scenario table "기대 결과")
INVOICE_TOTAL = Decimal(112)
PV_AMOUNT = Decimal(12)
PAY_AMT = 50
BALANCE_AFTER_PAYMENT = Decimal(62)


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any] | None:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchone()


def _all(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _pv_movements(db: psycopg.Connection, item_id: int) -> list[dict[str, Any]]:
    """The item's price variance movements, oldest first."""
    return _all(
        db,
        "SELECT id, document_dt, qty, amount, ref_key, parent_movement_id FROM mm_goods_movement"
        " WHERE item_id = %s AND mov_type = 'PV' ORDER BY id",
        item_id,
    )


def _invoiced_qty(db: psycopg.Connection, gr_line_id: int) -> Decimal:
    row = _one(db, "SELECT invoiced_qty FROM mm_goods_receipt_line WHERE id = %s", gr_line_id)
    assert row is not None
    return row["invoiced_qty"]


def _item_stock(db: psycopg.Connection, item_id: int) -> tuple[Decimal, Decimal]:
    """(bc_item.stk_val, on-hand qty over every mm_onhand row of the item)."""
    item = _one(db, "SELECT stk_val FROM bc_item WHERE id = %s", item_id)
    onhand = _one(db, "SELECT coalesce(sum(onhand_qty), 0) AS qty FROM mm_onhand WHERE item_id = %s", item_id)
    assert item is not None
    assert onhand is not None
    return item["stk_val"], onhand["qty"]


def _vendor_invoice_count(db: psycopg.Connection, vendor_id: int) -> int:
    row = _one(db, "SELECT count(*) AS n FROM mm_supplier_invoice WHERE vendor_id = %s", vendor_id)
    assert row is not None
    return row["n"]


def _invoice_db(db: psycopg.Connection, invoice_id: int) -> dict[str, Any] | None:
    return _one(db, "SELECT bal_amt, cls_amt, status, remarks FROM mm_supplier_invoice WHERE id = %s", invoice_id)


@pytest.mark.scenario
@pytest.mark.ts("MM-TS-021")
@pytest.mark.br("MM-BR-104")
@pytest.mark.br("MM-BR-105")
@pytest.mark.br("MM-BR-751")
@pytest.mark.br("MM-BR-752")
@pytest.mark.br("MM-BR-753")
@pytest.mark.br("MM-BR-754")
@pytest.mark.br("MM-BR-755")
@pytest.mark.br("MM-BR-757")
@pytest.mark.br("MM-BR-758")
@pytest.mark.br("MM-BR-759")
@pytest.mark.br("MM-BR-760")
@pytest.mark.br("MM-BR-761")
@pytest.mark.br("MM-BR-763")
@pytest.mark.br("MM-BR-953")
@pytest.mark.br("MM-BR-955")
def test_supplier_invoice_matches_receipts_posts_price_variance_and_locks_when_paid(
    api, db, error_lang, run_id, mm, vendor, stock_item
):
    item_id = stock_item["id"]
    vendor_id = vendor["id"]
    main = mm.main_warehouse_id
    po = approved_purchase_order(api, vendor_id, mm.today, item_id, PO_QTY, PO_PRC)
    po_line_id = po["lines"][0]["id"]
    g1 = expect(
        create_goods_receipt(api, vendor_id, mm.today, main, [receipt_line(item_id, G1_QTY, PO_PRC, main, po_line_id)]),
        201,
    )
    g2 = expect(
        create_goods_receipt(api, vendor_id, mm.today, main, [receipt_line(item_id, G2_QTY, PO_PRC, main, po_line_id)]),
        201,
    )
    g1_line = g1["lines"][0]["id"]
    g2_line = g2["lines"][0]["id"]
    currency = g1["currencyCode"]
    assert _item_stock(db, item_id) == (STOCK_VALUE_BEFORE, PO_QTY)

    # 1. Both receipt lines can be matched, in receipt date and number order
    lines = [row for row in open_receipt_lines(api, vendor_id, currency) if row["itemId"] == item_id]
    assert [row["goodsReceiptLineId"] for row in lines] == [g1_line, g2_line]
    assert [dec(row["openQty"]) for row in lines] == [G1_QTY, G2_QTY]

    # 2. G2 line qty 5 is above its open qty 4: refused, in ko and en
    ref_no = f"SI{run_id}"
    problem = expect_problem(
        create_supplier_invoice(
            error_lang, vendor_id, mm.today, [(g1_line, G1_QTY, INVOICE_PRC_G1), (g2_line, 5, PO_PRC)], ref_no=ref_no
        ),
        422,
        "MM-E-753",
    )
    assert problem["args"][0] == 2
    assert dec(problem["args"][1]) == G2_QTY
    assert _vendor_invoice_count(db, vendor_id) == 0

    # 3. Qty 4 without the price difference answer: G1 line price 12 differs from the PO price 10
    invoice_lines = [(g1_line, G1_QTY, INVOICE_PRC_G1), (g2_line, G2_QTY, PO_PRC)]
    problem = expect_problem(
        create_supplier_invoice(error_lang, vendor_id, mm.today, invoice_lines, ref_no=ref_no), 422, "MM-W-754"
    )
    assert problem.get("confirmField") == "confirmPriceDifference"
    assert problem["args"][0] == 1
    assert dec(problem["args"][1]) == INVOICE_PRC_G1
    assert dec(problem["args"][2]) == PO_PRC
    assert _vendor_invoice_count(db, vendor_id) == 0
    assert _pv_movements(db, item_id) == []

    # 4. The same with confirmPriceDifference: saved with a VI number, the price variance goes to stock value
    invoice = expect(
        create_supplier_invoice(api, vendor_id, mm.today, invoice_lines, ref_no=ref_no, confirm_price_difference=True),
        201,
    )
    assert re.fullmatch(rf"VI{mm.today:%y%m}\d{{6}}", invoice["invoiceNo"]), invoice["invoiceNo"]
    assert dec(invoice["totAmt"]) == INVOICE_TOTAL
    assert dec(invoice["balAmt"]) == INVOICE_TOTAL
    assert invoice["status"] == "OP"
    assert _invoiced_qty(db, g1_line) == G1_QTY
    assert _invoiced_qty(db, g2_line) == G2_QTY
    pv = _pv_movements(db, item_id)
    assert len(pv) == 1
    assert pv[0]["qty"] == 0
    assert pv[0]["amount"] == PV_AMOUNT
    assert pv[0]["document_dt"] == mm.today
    assert pv[0]["ref_key"] == invoice["invoiceNo"]
    assert _item_stock(db, item_id) == (INVOICE_TOTAL, PO_QTY)
    # Both receipts are fully matched (MM-BR-105); a receipt has no balance (MM-BR-112)
    assert get_goods_receipt(api, g1["id"])["status"] == "CL"
    assert get_goods_receipt(api, g2["id"])["status"] == "CL"

    # 5. The matched lines are no longer offered
    lines = [row for row in open_receipt_lines(api, vendor_id, currency) if row["itemId"] == item_id]
    assert lines == []

    # 6. Pay 50 of S1
    payment = expect(
        create_ap_payment(
            api, vendor_id, mm.today, code_in_use(api, "AP_PAYMENT_METHOD"), PAY_AMT, [(invoice["id"], PAY_AMT)]
        ),
        201,
    )
    stored = _invoice_db(db, invoice["id"])
    assert stored is not None
    assert stored["bal_amt"] == BALANCE_AFTER_PAYMENT
    assert stored["cls_amt"] == PAY_AMT
    assert stored["status"] == "PA"
    clears = _all(db, "SELECT supplier_invoice_id FROM mm_ap_clear WHERE ap_payment_id = %s", payment["id"])
    assert [row["supplier_invoice_id"] for row in clears] == [invoice["id"]]

    # 7. A paid invoice cannot change, in ko and en
    read = get_supplier_invoice(api, invoice["id"])
    request = supplier_invoice_update_request(read, remarks=f"{run_id} CHANGED")
    problem = expect_problem(error_lang.put(f"{SUPPLIER_INVOICES}/{invoice['id']}", json=request), 422, "MM-E-760")
    assert problem["args"][0] == invoice["invoiceNo"]
    assert _invoice_db(db, invoice["id"]) == stored

    # 8. A matched receipt cannot be deleted, in ko and en
    problem = expect_problem(delete_goods_receipt(error_lang, get_goods_receipt(api, g2["id"])), 422, "MM-E-104")
    assert problem["args"][0] == g2["grNo"]
    assert _one(db, "SELECT id FROM mm_goods_receipt WHERE id = %s", g2["id"]) is not None

    # 9. Deleting the payment gives the amount back
    expect(delete_ap_payment(api, get_ap_payment(api, payment["id"])), 204)
    stored = _invoice_db(db, invoice["id"])
    assert stored is not None
    assert stored["bal_amt"] == INVOICE_TOTAL
    assert stored["status"] == "OP"

    # 10. Deleting S1 takes back the matched qty and the price variance
    expect(delete_supplier_invoice(api, get_supplier_invoice(api, invoice["id"])), 204)
    assert _invoice_db(db, invoice["id"]) is None
    assert _invoiced_qty(db, g1_line) == 0
    assert _invoiced_qty(db, g2_line) == 0
    assert get_goods_receipt(api, g1["id"])["status"] == "OP"
    assert get_goods_receipt(api, g2["id"])["status"] == "OP"
    pv = _pv_movements(db, item_id)
    assert len(pv) == 2
    assert pv[1]["amount"] == -PV_AMOUNT
    assert pv[1]["parent_movement_id"] == pv[0]["id"]
    assert _item_stock(db, item_id) == (STOCK_VALUE_BEFORE, PO_QTY)
