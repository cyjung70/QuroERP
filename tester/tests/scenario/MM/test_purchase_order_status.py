"""MM purchase order status flow: draft, approve, change after approval (revision), close, cancel, line discount.

Scenario MM-TS-023 (tester/docs/scenarios/MM/MM-TS-023.md). Every test makes its own vendor V and stock item I, so its
orders do not mix with the orders of other tests. Status, revision number and approve, close and cancel times are
checked with SELECT on the test DB; data changes go through the API. Expected values are the ones the scenario gives.

The normal flow runs once in the default language; the error steps (2, 3, 4, 7, 9, 10) run with error_lang in ko and
en and are judged by the error code.
"""

from __future__ import annotations

import datetime as dt
import re
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    PURCHASE_ORDERS,
    approve_purchase_order,
    create_goods_receipt,
    dec,
    expect,
    expect_problem,
    get_purchase_order,
    open_po_lines,
    po_update_request,
    receipt_line,
)

PURCHASE_REQUESTS = "/api/mm/purchase-requests"

PO_QTY = 10
PO_PRC = 100
DC_RATE = 10
GR_PRC = 90

BUSINESS_RULES = [
    "MM-BR-013",
    "MM-BR-015",
    "MM-BR-017",
    "MM-BR-018",
    "MM-BR-019",
    "MM-BR-020",
    "MM-BR-021",
    "MM-BR-022",
    "MM-BR-023",
    "MM-BR-024",
    "MM-BR-025",
    "MM-BR-026",
    "MM-BR-027",
    "MM-BR-553",
]
pytestmark = [pytest.mark.scenario, pytest.mark.ts("MM-TS-023"), *(pytest.mark.br(br) for br in BUSINESS_RULES)]


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        row = cur.fetchone()
    assert row is not None, sql
    return row


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _po_db(db: psycopg.Connection, po_id: int) -> dict[str, Any]:
    return _one(
        db,
        "SELECT status, revision_no, incoterms, approved_at, approved_by, closed_at, closed_by, cancelled_at,"
        " cancelled_by FROM mm_purchase_order WHERE id = %s",
        po_id,
    )


def _po_line_db(db: psycopg.Connection, line_id: int) -> dict[str, Any]:
    return _one(
        db,
        "SELECT po_qty, gross_amt, dc_rate, dc_amt, po_amt, due_dt, warehouse_id, receipt_qty"
        " FROM mm_purchase_order_line WHERE id = %s",
        line_id,
    )


def _vendor_po_count(db: psycopg.Connection, vendor_id: int) -> int:
    return _count(db, "SELECT count(*) FROM mm_purchase_order WHERE vendor_id = %s", vendor_id)


def _vendor_receipt_count(db: psycopg.Connection, vendor_id: int) -> int:
    return _count(db, "SELECT count(*) FROM mm_goods_receipt WHERE vendor_id = %s", vendor_id)


def _p1_request(vendor_id: int, today: dt.date, warehouse: int, item_id: int, **line: Any) -> dict[str, Any]:
    """Step 1: P1 with header due date today + 7, warehouse MAIN, Incoterms FOB; the line leaves due date and warehouse
    out (MM-BR-026). The vendor price question is answered no (MM-BR-016). line overrides line values; a key of the
    header (incoterms) overrides the header."""
    header_keys = {"incoterms"}
    request: dict[str, Any] = {
        "vendorId": vendor_id,
        "poDt": today.isoformat(),
        "dueDt": (today + dt.timedelta(days=7)).isoformat(),
        "warehouseId": warehouse,
        "incoterms": "FOB",
        "lines": [{"itemId": item_id, "poQty": PO_QTY, "poPrc": PO_PRC, "dcRate": DC_RATE}],
        "updateVendorPrice": False,
    }
    for key, value in line.items():
        if key in header_keys:
            request[key] = value
        else:
            request["lines"][0][key] = value
    return request


def _with_line_qty(po: dict[str, Any], qty: int) -> dict[str, Any]:
    """The PUT body of the read order with line 1 quantity changed, vendor price question answered no."""
    request = po_update_request(po)
    request["lines"][0]["poQty"] = qty
    return request


def _action(api: ApiClient, po: dict[str, Any], action: str) -> Any:
    return api.post(f"{PURCHASE_ORDERS}/{po['id']}/{action}", json={"updatedAt": po["updatedAt"]})


# MM-TS-023 normal flow ----------------------------------------------------------------------------------------


def test_purchase_order_approve_revise_receive_close_and_cancel(api, db, mm, vendor, stock_item):
    item_id = stock_item["id"]
    main = mm.main_warehouse_id
    yymm = mm.today.strftime("%y%m")

    # Prior data 2: purchase request R, wished vendor V, line 1: I qty 5 (status OP)
    request = expect(
        api.post(
            PURCHASE_REQUESTS,
            json={
                "requestDt": mm.today.isoformat(),
                "needDt": (mm.today + dt.timedelta(days=7)).isoformat(),
                "lines": [{"itemId": item_id, "qty": 5, "warehouseId": main, "vendorId": vendor["id"]}],
            },
        ),
        201,
    )
    assert request["status"] == "OP"
    request_line_id = request["lines"][0]["id"]

    # 1. New P1: draft, PO number, line discount 10 % (MM-BR-015, MM-BR-025), header defaults on the line (MM-BR-026)
    po = expect(api.post(PURCHASE_ORDERS, json=_p1_request(vendor["id"], mm.today, main, item_id)), 201)
    assert re.fullmatch(rf"PO{yymm}\d{{6}}", po["poNo"]), po["poNo"]
    assert po["status"] == "DR"
    assert po["revisionNo"] == 0
    line = po["lines"][0]
    assert dec(line["grossAmt"]) == 1000
    assert dec(line["dcAmt"]) == 100
    assert dec(line["poAmt"]) == 900
    assert dec(po["grossAmt"]) == 1000
    assert dec(po["dcAmt"]) == 100
    assert dec(po["taxAmt"]) == 0
    assert dec(po["totPoAmt"]) == 900
    stored_line = _po_line_db(db, line["id"])
    assert stored_line["gross_amt"] == 1000
    assert stored_line["dc_rate"] == DC_RATE
    assert stored_line["dc_amt"] == 100
    assert stored_line["po_amt"] == 900
    assert stored_line["due_dt"] == mm.today + dt.timedelta(days=7)
    assert stored_line["warehouse_id"] == main
    assert _po_db(db, po["id"])["incoterms"] == "FOB"

    # 5. Approve: DR -> PO, same number (MM-BR-020, MM-BR-024)
    po_no = po["poNo"]
    po = expect(approve_purchase_order(api, po), 200)
    assert po["status"] == "PO"
    assert po["poNo"] == po_no
    stored = _po_db(db, po["id"])
    assert stored["status"] == "PO"
    assert stored["approved_at"] is not None
    assert stored["approved_by"]
    assert stored["revision_no"] == 0

    # 6. Change the approved order before any receipt: stays PO, revision 1 (MM-BR-021)
    po = expect(api.put(f"{PURCHASE_ORDERS}/{po['id']}", json=_with_line_qty(po, 12)), 200)
    assert po["status"] == "PO"
    assert po["revisionNo"] == 1
    assert dec(po["lines"][0]["poAmt"]) == 1080
    assert _po_db(db, po["id"])["revision_no"] == 1

    # 8. Receive 4 of 12: PO -> RE (MM-BR-018)
    expect(
        create_goods_receipt(
            api, vendor["id"], mm.today, main, [receipt_line(item_id, 4, GR_PRC, main, po["lines"][0]["id"])]
        ),
        201,
    )
    assert _po_db(db, po["id"])["status"] == "RE"
    assert _po_line_db(db, line["id"])["receipt_qty"] == 4

    # 11. Close the partly received order: RE -> MC (MM-BR-022)
    po = expect(_action(api, get_purchase_order(api, po["id"]), "close"), 200)
    assert po["status"] == "MC"
    stored = _po_db(db, po["id"])
    assert stored["status"] == "MC"
    assert stored["closed_at"] is not None
    assert stored["closed_by"]
    assert _po_line_db(db, line["id"])["receipt_qty"] == 4

    # 12. A closed order gives no open line to receive
    assert not [x for x in open_po_lines(api, vendor["id"]) if x["purchaseOrderLineId"] == line["id"]]

    # 13. P2 from the request line: draft; R line ordered 5, R status PO (MM-BR-553)
    p2 = expect(
        api.post(
            PURCHASE_ORDERS,
            json={
                "vendorId": vendor["id"],
                "poDt": mm.today.isoformat(),
                "lines": [
                    {
                        "itemId": item_id,
                        "poQty": 5,
                        "poPrc": PO_PRC,
                        "dcRate": 0,
                        "warehouseId": main,
                        "purchaseRequestLineId": request_line_id,
                    }
                ],
                "updateVendorPrice": False,
            },
        ),
        201,
    )
    assert p2["status"] == "DR"
    assert (
        _one(db, "SELECT ordered_qty FROM mm_purchase_request_line WHERE id = %s", request_line_id)["ordered_qty"] == 5
    )
    assert _one(db, "SELECT status FROM mm_purchase_request WHERE id = %s", request["id"])["status"] == "PO"

    # 14. Approve P2, then cancel it before any receipt: PO -> CN (MM-BR-023)
    p2 = expect(approve_purchase_order(api, p2), 200)
    assert p2["status"] == "PO"
    p2 = expect(_action(api, p2, "cancel"), 200)
    assert p2["status"] == "CN"
    stored = _po_db(db, p2["id"])
    assert stored["status"] == "CN"
    assert stored["cancelled_at"] is not None
    assert stored["cancelled_by"]

    # 15. The cancelled order line leaves the request: R back to OP, 5 remaining (MM-BR-553)
    request = expect(api.get(f"{PURCHASE_REQUESTS}/{request['id']}"), 200)
    assert request["status"] == "OP"
    assert dec(request["lines"][0]["remainingQty"]) == 5
    assert (
        _one(db, "SELECT ordered_qty FROM mm_purchase_request_line WHERE id = %s", request_line_id)["ordered_qty"] == 0
    )


# MM-TS-023 error steps ----------------------------------------------------------------------------------------


def test_purchase_order_discount_rate_or_incoterms_out_of_list_rejected(error_lang, db, mm, vendor, stock_item):
    main = mm.main_warehouse_id

    # 2. Line discount rate 101: outside 0~100 (MM-BR-025)
    request = _p1_request(vendor["id"], mm.today, main, stock_item["id"], dcRate=101)
    expect_problem(error_lang.post(PURCHASE_ORDERS, json=request), 422, "MM-E-025")
    assert _vendor_po_count(db, vendor["id"]) == 0

    # 3. Incoterms XYZ: not in the Incoterms 2020 list (MM-BR-027)
    request = _p1_request(vendor["id"], mm.today, main, stock_item["id"], incoterms="XYZ")
    expect_problem(error_lang.post(PURCHASE_ORDERS, json=request), 422, "MM-E-027")
    assert _vendor_po_count(db, vendor["id"]) == 0


def test_purchase_order_status_blocks_receipt_approve_change_and_cancel(api, error_lang, db, mm, vendor, stock_item):
    item_id = stock_item["id"]
    main = mm.main_warehouse_id

    # 1. P1 in draft
    po = expect(api.post(PURCHASE_ORDERS, json=_p1_request(vendor["id"], mm.today, main, item_id)), 201)
    line_id = po["lines"][0]["id"]

    # 4. A draft order cannot be received (MM-BR-024)
    r = create_goods_receipt(
        error_lang, vendor["id"], mm.today, main, [receipt_line(item_id, 1, GR_PRC, main, line_id)]
    )
    expect_problem(r, 422, "MM-E-024")
    assert _vendor_receipt_count(db, vendor["id"]) == 0
    assert _count(db, "SELECT count(*) FROM mm_goods_receipt_line WHERE purchase_order_line_id = %s", line_id) == 0

    # 5, 6. Approve, then change the approved order to qty 12 (revision 1)
    po = expect(approve_purchase_order(api, po), 200)
    po = expect(api.put(f"{PURCHASE_ORDERS}/{po['id']}", json=_with_line_qty(po, 12)), 200)
    assert po["revisionNo"] == 1

    # 7. An approved order cannot be approved again (MM-BR-020)
    expect_problem(approve_purchase_order(error_lang, po), 422, "MM-E-020")
    assert _po_db(db, po["id"])["status"] == "PO"

    # 8. Receive 4: RE
    expect(
        create_goods_receipt(api, vendor["id"], mm.today, main, [receipt_line(item_id, 4, GR_PRC, main, line_id)]),
        201,
    )

    # 9. An order with receipts cannot be changed (MM-BR-013)
    po = get_purchase_order(api, po["id"])
    r = error_lang.put(f"{PURCHASE_ORDERS}/{po['id']}", json=_with_line_qty(po, 20))
    expect_problem(r, 422, "MM-E-013")
    assert _po_line_db(db, line_id)["po_qty"] == 12

    # 10. nor cancelled (MM-BR-023)
    po = get_purchase_order(api, po["id"])
    expect_problem(_action(error_lang, po, "cancel"), 422, "MM-E-023")
    assert _po_db(db, po["id"])["status"] == "RE"
