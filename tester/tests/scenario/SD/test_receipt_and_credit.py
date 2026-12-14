"""SD AR flow: a receipt clears invoices and locks them, its delete gives the amounts back; a price adjustment Credit
Memo is applied to an invoice, which locks both, and the application is removed before the Credit Memo is deleted.

Scenarios SD-TS-004 and SD-TS-005 (tester/docs/scenarios/SD/). No country marker: tax code NONE and whole amounts give
the same results on a US and a KR test DB. Balances and stock are checked only with SELECT on the test DB; data
changes go through the API. Errors are checked in ko and en (error_lang) by code.
"""

from __future__ import annotations

import re
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.data import (
    CREDIT_MEMOS,
    SALES_INVOICES,
    ar_open_invoices,
    cm_update_request,
    create_ar_receipt,
    create_credit_memo,
    create_direct_invoice,
    credit_application,
    credit_memo_line,
    dec,
    delete_ar_receipt,
    delete_credit_memo,
    direct_invoice_line,
    expect,
    expect_problem,
    get_ar_receipt,
    get_credit_memo,
    get_item,
    get_sales_invoice,
    invoice_update_request,
    put_credit_application,
    void_sales_invoice,
)

# Credit Memo reasons cm_reason01..08 in order (SD-BR-208): only the second, Price Adjustment
PRICE_ADJUSTMENT = [False, True, False, False, False, False, False, False]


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


def _invoice_db(db: psycopg.Connection, invoice_id: int) -> dict[str, Any]:
    """The stored sales invoice (or Credit Memo) header: amounts as stored (a Credit Memo's are negative)."""
    row = _one(db, "SELECT type, status, tot_dn_amt, bal_amt FROM sd_sales_invoice WHERE id = %s", invoice_id)
    assert row is not None
    return row


def _onhand(db: psycopg.Connection, item_id: int, warehouse_id: int) -> Decimal:
    with db.cursor() as cur:
        cur.execute(
            "SELECT coalesce(sum(onhand_qty), 0) FROM mm_onhand WHERE item_id = %s AND warehouse_id = %s",
            (item_id, warehouse_id),
        )
        return cur.fetchone()[0]


def _receipt_count(db: psycopg.Connection, customer_id: int) -> int:
    return _count(db, "SELECT count(*) FROM sd_ar_receipt WHERE customer_id = %s", customer_id)


# SD-TS-004 ----------------------------------------------------------------------------------------------------


@pytest.fixture
def two_invoices(api, sd, customer, service_item) -> tuple[dict[str, Any], dict[str, Any]]:
    """Direct invoices of service item SV: D1 10 x 30 = 300 and D2 5 x 40 = 200 (SD-TS-004 "사전 데이터")."""
    sv = service_item["id"]
    d1 = expect(create_direct_invoice(api, customer["id"], sd.today, [(sv, 10, 30)], sd.no_tax_id), 201)
    d2 = expect(create_direct_invoice(api, customer["id"], sd.today, [(sv, 5, 40)], sd.no_tax_id), 201)
    assert dec(d1["totDnAmt"]) == 300
    assert dec(d2["totDnAmt"]) == 200
    return d1, d2


@pytest.mark.scenario
@pytest.mark.ts("SD-TS-004")
@pytest.mark.br("SD-BR-104")
@pytest.mark.br("SD-BR-105")
@pytest.mark.br("SD-BR-701")
@pytest.mark.br("SD-BR-705")
@pytest.mark.br("SD-BR-707")
@pytest.mark.br("SD-BR-709")
@pytest.mark.br("SD-BR-711")
@pytest.mark.br("SD-BR-712")
def test_receipt_clears_and_locks_invoices_and_delete_gives_amounts_back(
    api, db, error_lang, sd, customer, service_item, two_invoices
):
    d1, d2 = two_invoices
    yymm = sd.today.strftime("%y%m")

    # 1. Receipt of 450: D1 250, D2 190 + discount 10. The header total sent (999) is ignored; the server sums the lines
    receipt = expect(
        create_ar_receipt(api, customer["id"], sd.today, 450, [(d1["id"], 250, 0), (d2["id"], 190, 10)], totalAmt=999),
        201,
    )
    assert re.fullmatch(rf"CR{yymm}\d{{6}}", receipt["clsArNo"]), receipt["clsArNo"]
    assert dec(receipt["totalAmt"]) == 440
    assert dec(receipt["dcAmt"]) == 10
    assert dec(receipt["unappliedAmt"]) == 10
    stored1, stored2 = _invoice_db(db, d1["id"]), _invoice_db(db, d2["id"])
    assert stored1["bal_amt"] == 50
    assert stored2["bal_amt"] == 0
    assert stored1["status"] == "PA"
    assert stored2["status"] == "CL"
    clears = _rows(db, "SELECT sales_invoice_id, cls_dt FROM sd_ar_clear WHERE ar_receipt_id = %s", receipt["id"])
    assert len(clears) == 2
    assert all(row["cls_dt"] == sd.today for row in clears)

    # 2. An invoice with a receipt cannot be changed
    d1_read = get_sales_invoice(api, d1["id"])
    request = invoice_update_request(d1_read)
    request["lines"].append(direct_invoice_line(service_item["id"], 1, 30, sd.no_tax_id))
    expect_problem(error_lang.put(f"{SALES_INVOICES}/{d1['id']}", json=request), 422, "SD-E-104")
    assert _count(db, "SELECT count(*) FROM sd_sales_invoice_line WHERE sales_invoice_id = %s", d1["id"]) == 1
    assert _invoice_db(db, d1["id"])["tot_dn_amt"] == 300

    # 3. nor voided
    expect_problem(void_sales_invoice(error_lang, get_sales_invoice(api, d2["id"])), 422, "SD-E-104")
    assert _invoice_db(db, d2["id"])["status"] == "CL"

    # 4. 60 is above D1's balance of 50
    r = create_ar_receipt(error_lang, customer["id"], sd.today, 60, [(d1["id"], 60, 0)])
    expect_problem(r, 422, "SD-E-705")
    assert _receipt_count(db, customer["id"]) == 1
    assert _invoice_db(db, d1["id"])["bal_amt"] == 50

    # 5. Only D1 is still open to receive
    open_invoices = ar_open_invoices(api, customer["id"])
    assert [row["salesInvoiceId"] for row in open_invoices] == [d1["id"]]
    assert dec(open_invoices[0]["balAmt"]) == 50

    # 6. Delete the receipt: every line gives its amount and discount back
    expect(delete_ar_receipt(api, get_ar_receipt(api, receipt["id"])), 204)
    stored1, stored2 = _invoice_db(db, d1["id"]), _invoice_db(db, d2["id"])
    assert stored1["bal_amt"] == 300
    assert stored2["bal_amt"] == 200
    assert stored1["status"] == "OP"
    assert stored2["status"] == "OP"
    assert _one(db, "SELECT id FROM sd_ar_receipt WHERE id = %s", receipt["id"]) is None
    assert _count(db, "SELECT count(*) FROM sd_ar_clear WHERE ar_receipt_id = %s", receipt["id"]) == 0

    # 7. D2 can be voided again
    voided = expect(void_sales_invoice(api, get_sales_invoice(api, d2["id"])), 200)
    assert voided["status"] == "VO"

    # 8. The applied amount 150 is above the 100 received
    r = create_ar_receipt(error_lang, customer["id"], sd.today, 100, [(d1["id"], 150, 0)])
    expect_problem(r, 422, "SD-E-708")
    assert _receipt_count(db, customer["id"]) == 0
    assert _invoice_db(db, d1["id"])["bal_amt"] == 300


# SD-TS-005 ----------------------------------------------------------------------------------------------------


@pytest.mark.scenario
@pytest.mark.ts("SD-TS-005")
@pytest.mark.br("SD-BR-104")
@pytest.mark.br("SD-BR-201")
@pytest.mark.br("SD-BR-203")
@pytest.mark.br("SD-BR-205")
@pytest.mark.br("SD-BR-209")
@pytest.mark.br("SD-BR-251")
@pytest.mark.br("SD-BR-252")
@pytest.mark.br("SD-BR-253")
@pytest.mark.br("SD-BR-256")
@pytest.mark.br("SD-BR-261")
def test_price_adjustment_credit_memo_applied_locked_then_unapplied_and_deleted_without_stock(
    api, db, error_lang, sd, customer, new_item, receive, service_item
):
    main = sd.main_warehouse_id
    yymm = sd.today.strftime("%y%m")
    item = new_item("I", "INVENTORY")
    receive((item["id"], 10, 5))
    d = expect(create_direct_invoice(api, customer["id"], sd.today, [(service_item["id"], 6, 50)], sd.no_tax_id), 201)
    assert dec(d["totDnAmt"]) == 300
    moves_before = _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s", item["id"])

    # 1. Price adjustment Credit Memo of item I: shown positive, stored negative, no restock
    cm = expect(
        create_credit_memo(
            api, customer["id"], sd.today, PRICE_ADJUSTMENT, [(item["id"], 2, 50), (item["id"], 1, 50)], sd.no_tax_id
        ),
        201,
    )
    assert re.fullmatch(rf"CM{yymm}\d{{6}}", cm["dnNo"]), cm["dnNo"]
    assert [dec(line["dnQty"]) for line in cm["lines"]] == [2, 1]
    assert dec(cm["totDnAmt"]) == 150
    stored = _invoice_db(db, cm["id"])
    assert stored["type"] == "CM"
    assert stored["tot_dn_amt"] == -150
    assert stored["bal_amt"] == -150
    restock = _rows(db, "SELECT restock FROM sd_sales_invoice_line WHERE sales_invoice_id = %s", cm["id"])
    assert [row["restock"] for row in restock] == [False, False]
    assert _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s", item["id"]) == moves_before

    # 2. On-hand unchanged
    assert dec(get_item(api, item["id"])["onhandQty"]) == 10

    # 3. 200 is above the Credit Memo's 150
    window = credit_application(api, d["id"])
    r = put_credit_application(error_lang, window, sd.today, [{"creditMemoId": cm["id"], "clsAmt": 200}])
    expect_problem(r, 422, "SD-E-252")
    assert _count(db, "SELECT count(*) FROM sd_cm_apply WHERE sales_invoice_id = %s", d["id"]) == 0
    assert _invoice_db(db, d["id"])["bal_amt"] == 300

    # 4. Apply 150
    window = credit_application(api, d["id"])
    applied = expect(put_credit_application(api, window, sd.today, [{"creditMemoId": cm["id"], "clsAmt": 150}]), 200)
    assert dec(applied["balAmt"]) == 150
    stored_d, stored_cm = _invoice_db(db, d["id"]), _invoice_db(db, cm["id"])
    assert stored_d["bal_amt"] == 150
    assert stored_d["status"] == "PA"
    assert stored_cm["bal_amt"] == 0
    assert stored_cm["status"] == "CL"
    apply_row = _one(db, "SELECT total_amt FROM sd_cm_apply WHERE sales_invoice_id = %s AND apply_flag = 'I'", d["id"])
    assert apply_row is not None
    assert apply_row["total_amt"] == 150

    # 5. An applied Credit Memo cannot be changed
    request = cm_update_request(get_credit_memo(api, cm["id"]))
    request["lines"].append(credit_memo_line(item["id"], 1, 50, sd.no_tax_id))
    expect_problem(error_lang.put(f"{CREDIT_MEMOS}/{cm['id']}", json=request), 422, "SD-E-203")

    # 6. nor the invoice it was applied to
    request = invoice_update_request(get_sales_invoice(api, d["id"]))
    request["lines"].append(direct_invoice_line(service_item["id"], 1, 50, sd.no_tax_id))
    expect_problem(error_lang.put(f"{SALES_INVOICES}/{d['id']}", json=request), 422, "SD-E-104")

    # 7. Remove the application: the saved line left out is deleted and gives the amount back to both
    window = credit_application(api, d["id"])
    removed = expect(put_credit_application(api, window, sd.today, []), 200)
    assert dec(removed["balAmt"]) == 300
    assert _invoice_db(db, d["id"])["bal_amt"] == 300
    assert _invoice_db(db, cm["id"])["bal_amt"] == -150
    assert _count(db, "SELECT count(*) FROM sd_cm_apply WHERE sales_invoice_id = %s AND apply_flag = 'I'", d["id"]) == 0

    # 8. Delete the Credit Memo: no stock movement
    expect(delete_credit_memo(api, get_credit_memo(api, cm["id"])), 204)
    assert _one(db, "SELECT id FROM sd_sales_invoice WHERE id = %s", cm["id"]) is None
    assert _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s", item["id"]) == moves_before

    # 9. On-hand still 10
    assert dec(get_item(api, item["id"])["onhandQty"]) == 10
    assert _onhand(db, item["id"], main) == 10
