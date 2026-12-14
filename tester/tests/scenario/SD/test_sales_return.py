"""Sales returns: stock back at the original issue cost, the qty left to bill taken first, the Credit Memo, void.

Scenario SD-TS-018 (tester/docs/scenarios/SD/). No country marker: tax code NONE and whole prices give the same results
on a US and a KR test DB. Not serial: customer C2 gets its own billing flow SHIP_THEN_BILL, so the company default is
not changed. Return lines, stock movements, on-hand, Credit Memo amounts and the qty left to bill are checked with
SELECT on the test DB; data changes go through the API.

The second receipt G2 comes in at 11, so the moving average after it is above 5: a return that took the moving average
instead of the shipment's issue cost (SD-BR-555) would post another price than 5.
"""

from __future__ import annotations

import re
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    CREDIT_MEMOS,
    cm_update_request,
    create_customer,
    create_direct_shipment,
    create_shipment_invoice,
    credit_application,
    dec,
    expect,
    expect_problem,
    get_credit_memo,
    get_shipment,
    put_credit_application,
    unbilled_shipment_lines,
    void_shipment,
)

SALES_RETURNS = "/api/sd/sales-returns"
RETURNABLE_LINES = f"{SALES_RETURNS}/returnable-lines"

# Credit Memo reasons cm_reason01..08 in order (SD-BR-208, SD-BR-560): only the first, Broken
BROKEN = [True, False, False, False, False, False, False, False]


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


def _move_count(db: psycopg.Connection, item_id: int) -> int:
    return _one(db, "SELECT count(*) AS n FROM mm_goods_movement WHERE item_id = %s", item_id)["n"]


def _return_moves(db: psycopg.Connection, item_id: int, return_no: str) -> list[dict[str, Any]]:
    """The receipts of a return and their reversals, oldest first (ref_key is the return number)."""
    return _rows(
        db,
        "SELECT mov_type, qty, prc FROM mm_goods_movement WHERE item_id = %s AND ref_key = %s ORDER BY id",
        item_id,
        return_no,
    )


def _returns_of(db: psycopg.Connection, shipment_id: int) -> list[dict[str, Any]]:
    return _rows(db, "SELECT id, status FROM sd_sales_return WHERE shipment_id = %s ORDER BY id", shipment_id)


def _return_db(db: psycopg.Connection, return_id: int) -> dict[str, Any]:
    return _one(db, "SELECT return_no, status, cm_reason01 FROM sd_sales_return WHERE id = %s", return_id)


def _return_lines_db(db: psycopg.Connection, return_id: int) -> list[dict[str, Any]]:
    return _rows(
        db,
        "SELECT shipment_line_id, return_qty, unbilled_qty, credit_qty, cost_prc FROM sd_sales_return_line"
        " WHERE sales_return_id = %s ORDER BY seq",
        return_id,
    )


def _invoice_db(db: psycopg.Connection, invoice_id: int) -> dict[str, Any]:
    return _one(
        db,
        "SELECT status, tot_dn_amt, bal_amt, sales_return_id, cm_reason01, cm_reason02, updated_at"
        " FROM sd_sales_invoice WHERE id = %s",
        invoice_id,
    )


def _shipment_line_db(db: psycopg.Connection, shipment_line_id: int) -> dict[str, Any]:
    return _one(
        db,
        "SELECT ship_qty, billed_qty, returned_qty, returned_unbilled_qty FROM sd_shipment_line WHERE id = %s",
        shipment_line_id,
    )


def _shipment_status_db(db: psycopg.Connection, shipment_id: int) -> str:
    return _one(db, "SELECT status FROM sd_shipment WHERE id = %s", shipment_id)["status"]


def _get_return(api: ApiClient, return_id: int) -> dict[str, Any]:
    return expect(api.get(f"{SALES_RETURNS}/{return_id}"), 200)


def _create_return(
    api: ApiClient, shipment_id: int, lines: list[tuple[int, int]], reasons: list[bool] | None = None
) -> Any:
    """POST a return of the shipment dated today (ReturnDt null).

    Lines are (shipment line ID, qty); the stock comes back to the shipment line's warehouse.
    """
    request = {
        "shipmentId": shipment_id,
        "returnDt": None,
        "reasons": reasons,
        "remarks": None,
        "lines": [{"shipmentLineId": line, "warehouseId": None, "returnQty": qty} for line, qty in lines],
    }
    return api.post(SALES_RETURNS, json=request)


def _void_return(api: ApiClient, sales_return: dict[str, Any]) -> Any:
    return api.post(
        f"{SALES_RETURNS}/{sales_return['salesReturnId']}/void", json={"updatedAt": sales_return["updatedAt"]}
    )


@pytest.mark.scenario
@pytest.mark.ts("SD-TS-018")
@pytest.mark.br("SD-BR-115")
@pytest.mark.br("SD-BR-551")
@pytest.mark.br("SD-BR-552")
@pytest.mark.br("SD-BR-553")
@pytest.mark.br("SD-BR-555")
@pytest.mark.br("SD-BR-556")
@pytest.mark.br("SD-BR-557")
@pytest.mark.br("SD-BR-558")
@pytest.mark.br("SD-BR-559")
@pytest.mark.br("SD-BR-561")
@pytest.mark.br("SD-BR-251")
@pytest.mark.br("MM-BR-601")
def test_sales_return_original_cost_unbilled_first_auto_credit_memo_and_void(
    api, db, error_lang, sd, data_key, customer, new_item, receive
):
    main = sd.main_warehouse_id
    c_id = customer["id"]
    assert customer["billingFlow"] == "SHIP_AND_BILL"
    c2 = create_customer(api, f"{data_key}C2", sd.no_tax_id, billingFlow="SHIP_THEN_BILL")
    assert c2["billingFlow"] == "SHIP_THEN_BILL"
    c2_id = c2["id"]
    item = new_item("I", "INVENTORY")
    item_id = item["id"]

    # Before the steps: G1 10 at 5, H1 4 billed with D1 120, H2 3 to C2 with 1 billed on D2, G2 2 at 11
    receive((item_id, 10, 5))
    assert _onhand(db, item_id, main) == 10
    h1 = expect(create_direct_shipment(api, c_id, sd.today, main, item_id, 4, 30, sd.no_tax_id), 201)
    d1_id = h1["salesInvoiceId"]
    assert d1_id is not None
    assert _invoice_db(db, d1_id)["tot_dn_amt"] == 120
    h1_line_id = get_shipment(api, h1["id"])["lines"][0]["id"]
    h2 = expect(create_direct_shipment(api, c2_id, sd.today, main, item_id, 3, 30, sd.no_tax_id), 201)
    assert h2["salesInvoiceId"] is None
    h2_read = get_shipment(api, h2["id"])
    h2_line_id = h2_read["lines"][0]["id"]
    currency = h2_read["currencyCode"]
    unbilled = [line for line in unbilled_shipment_lines(api, c2_id, currency) if line["shipmentId"] == h2["id"]]
    assert [dec(line["unbilledQty"]) for line in unbilled] == [3]
    expect(create_shipment_invoice(api, c2_id, sd.today, [(unbilled[0], 1)]), 201)
    assert _shipment_line_db(db, h2_line_id)["billed_qty"] == 1
    assert _onhand(db, item_id, main) == 3
    receive((item_id, 2, 11))
    assert _onhand(db, item_id, main) == 5

    # 1. H1's line: shipped 4, nothing returned, all 4 returnable, nothing left to bill
    lines = expect(api.get(RETURNABLE_LINES, params={"shipmentId": h1["id"]}), 200)
    assert len(lines) == 1
    line = lines[0]
    assert (line["shipmentLineId"], line["itemId"]) == (h1_line_id, item_id)
    assert [dec(line[k]) for k in ("shipQty", "returnedQty", "returnableQty", "unbilledQty")] == [4, 0, 4, 0]

    # 2. 5 is above the returnable 4: nothing saved, no stock movement
    moves = _move_count(db, item_id)
    r = _create_return(error_lang, h1["id"], [(h1_line_id, 5)])
    problem = expect_problem(r, 422, "SD-E-553")
    assert [dec(str(a)) for a in problem["args"]] == [1, 4]
    assert _returns_of(db, h1["id"]) == []
    assert _move_count(db, item_id) == moves

    # 3. Return 2 of H1 for Broken: all billed, so all 2 are Credit qty, back in at the issue cost 5
    created = expect(_create_return(api, h1["id"], [(h1_line_id, 2)], BROKEN), 201)
    r1_id, cm1_id = created["salesReturnId"], created["creditMemoId"]
    assert re.fullmatch(rf"SR{sd.today:%y%m}\d{{6}}", created["returnNo"]), created["returnNo"]
    assert created["creditMemoNo"] is not None
    assert cm1_id is not None
    r1_no = created["returnNo"]
    stored = _return_db(db, r1_id)
    assert (stored["return_no"], stored["status"], stored["cm_reason01"]) == (r1_no, "OP", True)
    r1_lines = _return_lines_db(db, r1_id)
    assert [(x["shipment_line_id"], x["return_qty"], x["unbilled_qty"], x["credit_qty"]) for x in r1_lines] == [
        (h1_line_id, 2, 0, 2)
    ]
    assert r1_lines[0]["cost_prc"] == 5
    assert [(m["mov_type"], m["qty"], m["prc"]) for m in _return_moves(db, item_id, r1_no)] == [("RT", 2, 5)]
    assert _onhand(db, item_id, main) == 7
    cm1 = _invoice_db(db, cm1_id)
    assert (cm1["tot_dn_amt"], cm1["bal_amt"]) == (-60, -60)
    assert cm1["sales_return_id"] == r1_id
    assert (cm1["cm_reason01"], cm1["cm_reason02"]) == (True, False)
    # The Credit Memo posts no stock movement of its own: only the one RT
    assert _move_count(db, item_id) == moves + 1

    # 4. A Credit Memo a return made cannot be changed on the Credit Memo screen
    request = cm_update_request(get_credit_memo(api, cm1_id))
    request["lines"][0]["dnPrc"] = 25
    expect_problem(error_lang.put(f"{CREDIT_MEMOS}/{cm1_id}", json=request), 422, "SD-E-558")
    after = _invoice_db(db, cm1_id)
    assert (after["tot_dn_amt"], after["bal_amt"], after["updated_at"]) == (-60, -60, cm1["updated_at"])

    # 5. A shipment with a return that is not void cannot be voided
    h1_status = _shipment_status_db(db, h1["id"])
    expect_problem(void_shipment(error_lang, get_shipment(api, h1["id"])), 422, "SD-E-561")
    assert _shipment_status_db(db, h1["id"]) == h1_status
    assert _onhand(db, item_id, main) == 7

    # 6. Return all 3 of H2: the 2 left to bill go first, the 1 billed on D2 is the Credit qty
    created = expect(_create_return(api, h2["id"], [(h2_line_id, 3)]), 201)
    r2_id, cm2_id = created["salesReturnId"], created["creditMemoId"]
    assert created["creditMemoNo"] is not None
    assert cm2_id is not None
    r2_no = created["returnNo"]
    r2_lines = _return_lines_db(db, r2_id)
    assert [(x["return_qty"], x["unbilled_qty"], x["credit_qty"], x["cost_prc"]) for x in r2_lines] == [(3, 2, 1, 5)]
    assert _invoice_db(db, cm2_id)["tot_dn_amt"] == -30
    assert [(m["mov_type"], m["qty"], m["prc"]) for m in _return_moves(db, item_id, r2_no)] == [("RT", 3, 5)]
    assert _onhand(db, item_id, main) == 10
    stored = _shipment_line_db(db, h2_line_id)
    assert (stored["returned_qty"], stored["returned_unbilled_qty"]) == (3, 2)

    # 7. Nothing of H2 is left to bill: 3 shipped - 1 billed - 2 returned
    unbilled = unbilled_shipment_lines(api, c2_id, currency)
    assert [x for x in unbilled if x["shipmentId"] == h2["id"]] == []
    stored = _shipment_line_db(db, h2_line_id)
    assert stored["ship_qty"] - stored["billed_qty"] - stored["returned_unbilled_qty"] == 0

    # 8. Apply 60 of R1's Credit Memo to D1
    window = credit_application(api, d1_id)
    applied = expect(put_credit_application(api, window, sd.today, [{"creditMemoId": cm1_id, "clsAmt": 60}]), 200)
    assert dec(applied["balAmt"]) == 60
    assert _invoice_db(db, d1_id)["bal_amt"] == 60
    assert _invoice_db(db, cm1_id)["bal_amt"] == 0

    # 9. A return whose Credit Memo is applied cannot be voided
    r = _void_return(error_lang, _get_return(api, r1_id))
    expect_problem(r, 409, "SD-E-559")
    assert _return_db(db, r1_id)["status"] == "OP"
    assert _return_moves(db, item_id, r1_no) == [{"mov_type": "RT", "qty": 2, "prc": 5}]
    assert _onhand(db, item_id, main) == 7 + 3

    # 10. Remove the application: D1 is owed 120 again
    window = credit_application(api, d1_id)
    removed = expect(put_credit_application(api, window, sd.today, []), 200)
    assert dec(removed["balAmt"]) == 120
    assert _invoice_db(db, d1_id)["bal_amt"] == 120
    assert _invoice_db(db, cm1_id)["bal_amt"] == -60

    # 11. Void R1: the return and its Credit Memo void, the 2 go out again
    voided = expect(_void_return(api, _get_return(api, r1_id)), 200)
    assert voided["status"] == "VO"
    assert _return_db(db, r1_id)["status"] == "VO"
    assert _invoice_db(db, cm1_id)["status"] == "VO"
    assert [m["qty"] for m in _return_moves(db, item_id, r1_no)] == [2, -2]
    assert _onhand(db, item_id, main) == 8
    stored = _shipment_line_db(db, h1_line_id)
    assert (stored["returned_qty"], stored["returned_unbilled_qty"]) == (0, 0)

    # 12. Void R2: the return and its Credit Memo void, the 3 go out again
    voided = expect(_void_return(api, _get_return(api, r2_id)), 200)
    assert voided["status"] == "VO"
    assert _return_db(db, r2_id)["status"] == "VO"
    assert _invoice_db(db, cm2_id)["status"] == "VO"
    assert [m["qty"] for m in _return_moves(db, item_id, r2_no)] == [3, -3]
    assert _onhand(db, item_id, main) == 5
    stored = _shipment_line_db(db, h2_line_id)
    assert (stored["returned_qty"], stored["returned_unbilled_qty"]) == (0, 0)

    # 13. H2 has 2 left to bill again
    unbilled = [x for x in unbilled_shipment_lines(api, c2_id, currency) if x["shipmentId"] == h2["id"]]
    assert [(x["shipmentLineId"], dec(x["unbilledQty"])) for x in unbilled] == [(h2_line_id, 2)]
