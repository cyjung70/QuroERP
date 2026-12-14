"""MM vendor return: a return before matching, a return after matching with its Debit Memo, payment netting and void.

Scenario MM-TS-022 (tester/docs/scenarios/MM/MM-TS-022.md), negative stock mode DENY. Returned and matched qty, VR and
PV movements, the Debit Memo and the item's stock value are checked only with SELECT on the test DB; data changes go
through the API. Each run makes a new item, so its cost is its own.
"""

from __future__ import annotations

import re
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.data import (
    INVENTORY_STATEMENT_DETAIL,
    SUPPLIER_INVOICES,
    ap_open_invoices,
    code_in_use,
    create_ap_payment,
    create_goods_receipt,
    create_supplier_invoice,
    create_vendor_return,
    dec,
    delete_ap_payment,
    delete_goods_receipt,
    expect,
    expect_problem,
    get_ap_payment,
    get_goods_receipt,
    get_supplier_invoice,
    get_vendor_return,
    receipt_line,
    supplier_invoice_update_request,
    void_vendor_return,
)

# Prerequisite data of the scenario
GR_QTY = 10
GR_PRC = 10
INVOICE_QTY = 6
INVOICE_PRC = 12
INVOICE_TOTAL = Decimal(72)

# Expected results (scenario table "기대 결과")
R1_QTY = 3
R2_QTY = 4
DEBIT_QTY = 3
DEBIT_TOTAL = Decimal(-36)
DEBIT_PV = Decimal(-6)


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any] | None:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchone()


def _all(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _movements(db: psycopg.Connection, item_id: int, mov_type: str) -> list[dict[str, Any]]:
    """The item's movements of one type, oldest first."""
    return _all(
        db,
        "SELECT id, qty, prc, amount, ref_key, parent_movement_id FROM mm_goods_movement"
        " WHERE item_id = %s AND mov_type = %s ORDER BY id",
        item_id,
        mov_type,
    )


def _receipt_line(db: psycopg.Connection, gr_line_id: int) -> tuple[Decimal, Decimal]:
    """(returned_qty, invoiced_qty) of the receipt line."""
    row = _one(db, "SELECT returned_qty, invoiced_qty FROM mm_goods_receipt_line WHERE id = %s", gr_line_id)
    assert row is not None
    return row["returned_qty"], row["invoiced_qty"]


def _stock_value(db: psycopg.Connection, item_id: int) -> Decimal:
    row = _one(db, "SELECT stk_val FROM bc_item WHERE id = %s", item_id)
    assert row is not None
    return row["stk_val"]


def _onhand(db: psycopg.Connection, item_id: int) -> Decimal:
    row = _one(db, "SELECT coalesce(sum(onhand_qty), 0) AS qty FROM mm_onhand WHERE item_id = %s", item_id)
    assert row is not None
    return row["qty"]


def _returns(db: psycopg.Connection, gr_id: int) -> list[dict[str, Any]]:
    return _all(db, "SELECT id, status FROM mm_vendor_return WHERE goods_receipt_id = %s ORDER BY id", gr_id)


def _return_line_debit_qty(db: psycopg.Connection, return_id: int) -> list[Decimal]:
    rows = _all(db, "SELECT debit_qty FROM mm_vendor_return_line WHERE vendor_return_id = %s ORDER BY seq", return_id)
    return [row["debit_qty"] for row in rows]


def _invoice(db: psycopg.Connection, invoice_id: int) -> dict[str, Any]:
    row = _one(
        db,
        "SELECT invoice_no, type, vendor_return_id, tot_amt, bal_amt, status, remarks FROM mm_supplier_invoice"
        " WHERE id = %s",
        invoice_id,
    )
    assert row is not None
    return row


def _payment_count(db: psycopg.Connection, vendor_id: int) -> int:
    row = _one(db, "SELECT count(*) AS n FROM mm_ap_payment WHERE vendor_id = %s", vendor_id)
    assert row is not None
    return row["n"]


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("MM-TS-022")
@pytest.mark.br("MM-BR-104")
@pytest.mark.br("MM-BR-762")
@pytest.mark.br("MM-BR-781")
@pytest.mark.br("MM-BR-782")
@pytest.mark.br("MM-BR-783")
@pytest.mark.br("MM-BR-785")
@pytest.mark.br("MM-BR-786")
@pytest.mark.br("MM-BR-787")
@pytest.mark.br("MM-BR-788")
@pytest.mark.br("MM-BR-789")
@pytest.mark.br("MM-BR-790")
@pytest.mark.br("MM-BR-953")
@pytest.mark.br("MM-BR-954")
@pytest.mark.br("MM-BR-957")
@pytest.mark.br("MM-BR-961")
@pytest.mark.parametrize("negative_stock_mode", ["DENY"], indirect=True)
def test_vendor_return_makes_debit_memo_nets_in_payment_and_voids(
    api, db, error_lang, negative_stock_mode, run_id, mm, vendor, stock_item
):
    item_id = stock_item["id"]
    vendor_id = vendor["id"]
    main = mm.main_warehouse_id
    pay_method = code_in_use(api, "AP_PAYMENT_METHOD")
    gr = expect(
        create_goods_receipt(api, vendor_id, mm.today, main, [receipt_line(item_id, GR_QTY, GR_PRC, main)]), 201
    )
    gr_line = gr["lines"][0]["id"]
    currency = gr["currencyCode"]
    s1 = expect(
        create_supplier_invoice(
            api,
            vendor_id,
            mm.today,
            [(gr_line, INVOICE_QTY, INVOICE_PRC)],
            ref_no=f"SI{run_id}",
            confirm_price_difference=True,
        ),
        201,
    )
    assert dec(s1["totAmt"]) == INVOICE_TOTAL
    assert _stock_value(db, item_id) == 112

    # 1. Qty 11 is above the returnable qty 10: refused, in ko and en
    problem = expect_problem(create_vendor_return(error_lang, gr["id"], mm.today, [(gr_line, 11)]), 422, "MM-E-783")
    assert problem["args"][0] == 1
    assert dec(problem["args"][1]) == GR_QTY
    assert _returns(db, gr["id"]) == []

    # 2. R1 of 3 takes uninvoiced qty only: no Debit Memo
    r1 = expect(create_vendor_return(api, gr["id"], mm.today, [(gr_line, R1_QTY)]), 201)
    assert re.fullmatch(rf"VR{mm.today:%y%m}\d{{6}}", r1["returnNo"]), r1["returnNo"]
    assert r1["debitMemoId"] is None
    vr = _movements(db, item_id, "VR")
    assert len(vr) == 1
    assert (vr[0]["qty"], vr[0]["prc"], vr[0]["amount"]) == (-R1_QTY, GR_PRC, -30)
    assert _receipt_line(db, gr_line) == (R1_QTY, INVOICE_QTY)
    assert _return_line_debit_qty(db, r1["vendorReturnId"]) == [0]
    assert _stock_value(db, item_id) == 82

    # 3. R2 of 4: 1 uninvoiced, 3 matched -> Debit Memo D1 at the invoice price
    r2 = expect(create_vendor_return(api, gr["id"], mm.today, [(gr_line, R2_QTY)]), 201)
    d1_id = r2["debitMemoId"]
    assert d1_id is not None
    assert re.fullmatch(rf"VI{mm.today:%y%m}\d{{6}}", r2["debitMemoNo"]), r2["debitMemoNo"]
    assert _return_line_debit_qty(db, r2["vendorReturnId"]) == [DEBIT_QTY]
    d1 = _invoice(db, d1_id)
    assert d1["type"] == "DM"
    assert d1["vendor_return_id"] == r2["vendorReturnId"]
    assert d1["tot_amt"] == DEBIT_TOTAL
    assert d1["bal_amt"] == DEBIT_TOTAL
    assert d1["status"] == "OP"
    d1_lines = _all(db, "SELECT qty, prc FROM mm_supplier_invoice_line WHERE supplier_invoice_id = %s", d1_id)
    assert [(row["qty"], row["prc"]) for row in d1_lines] == [(-DEBIT_QTY, INVOICE_PRC)]
    vr = _movements(db, item_id, "VR")
    assert len(vr) == 2
    assert (vr[1]["qty"], vr[1]["amount"]) == (-R2_QTY, -40)
    d1_pv = [m for m in _movements(db, item_id, "PV") if m["ref_key"] == d1["invoice_no"]]
    assert [m["amount"] for m in d1_pv] == [DEBIT_PV]
    assert _receipt_line(db, gr_line) == (R1_QTY + R2_QTY, INVOICE_QTY - DEBIT_QTY)
    # The 3 left are worth the invoice price 12 x 3
    assert _stock_value(db, item_id) == 36
    assert _onhand(db, item_id) == 3

    # 4. A Debit Memo changes only through its return, in ko and en
    read = get_supplier_invoice(api, d1_id)
    request = supplier_invoice_update_request(read, remarks=f"{run_id} CHANGED")
    problem = expect_problem(error_lang.put(f"{SUPPLIER_INVOICES}/{d1_id}", json=request), 422, "MM-E-762")
    assert problem["args"][0] == d1["invoice_no"]
    assert _invoice(db, d1_id) == d1

    # 5. S1 and D1 can be paid, in due date and number order; the receipt itself is not offered
    rows = ap_open_invoices(api, vendor_id, currency)
    assert [(row["supplierInvoiceId"], dec(row["balAmt"])) for row in rows] == [
        (s1["id"], INVOICE_TOTAL),
        (d1_id, DEBIT_TOTAL),
    ]

    # 6. A payment of the Debit Memo alone has a negative total, in ko and en
    problem = expect_problem(
        create_ap_payment(error_lang, vendor_id, mm.today, pay_method, 0, [(d1_id, DEBIT_TOTAL)]), 422, "MM-E-957"
    )
    assert dec(problem["args"][0]) == DEBIT_TOTAL
    assert _payment_count(db, vendor_id) == 0

    # 7. S1 72 netted with D1 -36: paid 36
    payment = expect(
        create_ap_payment(api, vendor_id, mm.today, pay_method, 36, [(s1["id"], INVOICE_TOTAL), (d1_id, DEBIT_TOTAL)]),
        201,
    )
    assert dec(payment["totalAmt"]) == 36
    for invoice_id in (s1["id"], d1_id):
        stored = _invoice(db, invoice_id)
        assert stored["bal_amt"] == 0
        assert stored["status"] == "CL"

    # 8. R2 cannot be voided while its Debit Memo is paid, in ko and en
    problem = expect_problem(
        void_vendor_return(error_lang, get_vendor_return(api, r2["vendorReturnId"])), 409, "MM-E-789"
    )
    assert problem["args"][0] == r2["returnNo"]
    assert [row["status"] for row in _returns(db, gr["id"]) if row["id"] == r2["vendorReturnId"]] == ["OP"]

    # 9. Deleting the payment gives the balances back
    expect(delete_ap_payment(api, get_ap_payment(api, payment["id"])), 204)
    assert _invoice(db, s1["id"])["bal_amt"] == INVOICE_TOTAL
    assert _invoice(db, d1_id)["bal_amt"] == DEBIT_TOTAL

    # 10. Void R2: the return and D1 are void, the VR and PV movements are reversed
    voided = expect(void_vendor_return(api, get_vendor_return(api, r2["vendorReturnId"])), 200)
    assert voided["status"] == "VO"
    assert [row["status"] for row in _returns(db, gr["id"]) if row["id"] == r2["vendorReturnId"]] == ["VO"]
    assert _invoice(db, d1_id)["status"] == "VO"
    vr = _movements(db, item_id, "VR")
    assert len(vr) == 3
    assert vr[2]["qty"] == R2_QTY
    assert vr[2]["parent_movement_id"] == vr[1]["id"]
    pv_reversals = [m for m in _movements(db, item_id, "PV") if m["parent_movement_id"] == d1_pv[0]["id"]]
    assert [m["amount"] for m in pv_reversals] == [-DEBIT_PV]
    assert _receipt_line(db, gr_line) == (R1_QTY, INVOICE_QTY)
    assert _stock_value(db, item_id) == 82

    # 11. A receipt with matched and returned lines cannot be deleted, in ko and en
    problem = expect_problem(delete_goods_receipt(error_lang, get_goods_receipt(api, gr["id"])), 422, "MM-E-104")
    assert problem["args"][0] == gr["grNo"]
    assert _one(db, "SELECT id FROM mm_goods_receipt WHERE id = %s", gr["id"]) is not None

    # 12. A payment amount below the line total, in ko and en
    problem = expect_problem(
        create_ap_payment(error_lang, vendor_id, mm.today, pay_method, 10, [(s1["id"], 20)]), 422, "MM-E-958"
    )
    assert dec(problem["args"][0]) == 10
    assert dec(problem["args"][1]) == 20
    assert _payment_count(db, vendor_id) == 0
    assert _invoice(db, s1["id"])["bal_amt"] == INVOICE_TOTAL

    # 13. Inventory statement detail: received 10, issued 0, other -3 (the void cancels R2), closing 7
    params = {"curDt": mm.today.isoformat(), "itemClass": stock_item["itemClass"], "itemCd": stock_item["itemCd"]}
    rows = [row for row in expect(api.get(INVENTORY_STATEMENT_DETAIL, params=params), 200) if row["itemId"] == item_id]
    assert len(rows) == 1
    row = rows[0]
    assert dec(row["purchaseQty"]) == GR_QTY
    assert dec(row["salesQty"]) == 0
    assert dec(row["diffQty"]) == -R1_QTY
    assert dec(row["onhandQty"]) == GR_QTY - R1_QTY
    assert _onhand(db, item_id) == GR_QTY - R1_QTY
