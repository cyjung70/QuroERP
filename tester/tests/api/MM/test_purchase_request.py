"""MM-TS-020: one purchase order takes lines of two purchase requests, the wished vendor filters the lines, an ordered
line cannot be deleted, a closed request gives no more, and deleting the order gives the ordered quantities back.

Not serial: it changes no company-wide setting. No country marker: tax code NONE and whole prices. Dates come from the
run date (company time zone). Errors are checked in ko and en (error_lang) by code. DB checks are SELECT only.
"""

from __future__ import annotations

import datetime as dt
from typing import Any

import httpx
import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    PURCHASE_ORDERS,
    company_today,
    create_stock_item,
    create_vendor,
    dec,
    expect,
    expect_problem,
    num,
    tax_code_id,
    unique_key,
    warehouse_id,
)

PURCHASE_REQUESTS = "/api/mm/purchase-requests"
OPEN_REQUEST_LINES = f"{PURCHASE_ORDERS}/open-request-lines"


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any] | None:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchone()


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _ordered_qty(db: psycopg.Connection, line_id: int) -> Any:
    return _one(db, "SELECT ordered_qty FROM mm_purchase_request_line WHERE id = %s", line_id)["ordered_qty"]


def _request_status(db: psycopg.Connection, request_id: int) -> str:
    return _one(db, "SELECT status FROM mm_purchase_request WHERE id = %s", request_id)["status"]


def request_line(item_id: int, qty: int, warehouse: int, vendor_id: int | None = None) -> dict[str, Any]:
    """A new request line; vendor_id is the wished vendor, None for any (MM-BR-554)."""
    return {"itemId": item_id, "qty": num(qty), "warehouseId": warehouse, "vendorId": vendor_id}


def create_purchase_request(
    api: ApiClient, request_dt: dt.date, need_dt: dt.date, lines: list[dict[str, Any]]
) -> httpx.Response:
    """POST a purchase request of the signed-in user (MM-BR-551)."""
    request = {"requestDt": request_dt.isoformat(), "needDt": need_dt.isoformat(), "lines": lines}
    return api.post(PURCHASE_REQUESTS, json=request)


def get_purchase_request(api: ApiClient, request_id: int) -> dict[str, Any]:
    return expect(api.get(f"{PURCHASE_REQUESTS}/{request_id}"), 200)


def pr_update_request(pr: dict[str, Any], lines: list[dict[str, Any]]) -> dict[str, Any]:
    """The PUT body of a read purchase request with the given saved lines as read (lines left out are deleted)."""
    return {
        "requesterId": pr["requesterId"],
        "requestDt": pr["requestDt"],
        "needDt": pr["needDt"],
        "remarks": pr["remarks"],
        "lines": [
            {
                "id": line["id"],
                "itemId": line["itemId"],
                "qty": num(line["qty"]),
                "warehouseId": line["warehouseId"],
                "vendorId": line["vendorId"],
            }
            for line in lines
        ],
        "updatedAt": pr["updatedAt"],
    }


def order_from_requests(
    api: ApiClient, vendor_id: int, po_dt: dt.date, lines: list[tuple[dict[str, Any], int]], prc: int = 10
) -> httpx.Response:
    """POST a purchase order of request lines (MM-BR-554). Lines are (request line as read, qty); the price is given."""
    request = {
        "vendorId": vendor_id,
        "poDt": po_dt.isoformat(),
        "lines": [
            {
                "itemId": line["itemId"],
                "poQty": num(qty),
                "poPrc": num(prc),
                "dcRate": 0,
                "warehouseId": line["warehouseId"],
                "purchaseRequestLineId": line["id"],
            }
            for line, qty in lines
        ],
        "updateVendorPrice": False,
    }
    return api.post(PURCHASE_ORDERS, json=request)


@pytest.fixture
def request_masters(api: ApiClient, run_id: str, base_codes: dict[str, list[str]]) -> dict[str, Any]:
    """Vendors V1, V2 (tax code NONE), items I1, I2, requests R1 and R2.

    R1: today, need today + 7, line 1 I1 x 5 wished V1, line 2 I2 x 2 wished V2. R2: today, line 1 I1 x 3, any vendor.
    """
    key = unique_key(run_id)
    today = company_today(api)
    no_tax = tax_code_id(api)
    main = warehouse_id(api)
    item_class = base_codes["ITEM_CLASS"][0]
    v1 = create_vendor(api, f"{key}V1", no_tax)
    v2 = create_vendor(api, f"{key}V2", no_tax)
    i1 = create_stock_item(api, f"{key}1", item_class)
    i2 = create_stock_item(api, f"{key}2", item_class)
    r1 = expect(
        create_purchase_request(
            api,
            today,
            today + dt.timedelta(days=7),
            [request_line(i1["id"], 5, main, v1["id"]), request_line(i2["id"], 2, main, v2["id"])],
        ),
        201,
    )
    r2 = expect(create_purchase_request(api, today, today, [request_line(i1["id"], 3, main)]), 201)
    return {"today": today, "main": main, "v1": v1, "i1": i1, "r1": r1, "r2": r2}


@pytest.mark.api
@pytest.mark.ts("MM-TS-020")
@pytest.mark.br("MM-BR-551")
@pytest.mark.br("MM-BR-552")
@pytest.mark.br("MM-BR-553")
@pytest.mark.br("MM-BR-554")
@pytest.mark.br("MM-BR-555")
@pytest.mark.br("MM-BR-556")
def test_requests_to_one_order_wished_vendor_and_close(api, db, error_lang, request_masters):
    today, main = request_masters["today"], request_masters["main"]
    v1, i1 = request_masters["v1"], request_masters["i1"]
    r1, r2 = request_masters["r1"], request_masters["r2"]
    po_links_sql = "SELECT count(*) FROM mm_purchase_order_line WHERE purchase_request_line_id = %s"
    r1_line1, r1_line2 = r1["lines"]
    r2_line1 = r2["lines"][0]
    assert r1["requestNo"].startswith(f"PR{today:%y%m}")
    item_lines_sql = "SELECT count(*) FROM mm_purchase_request_line WHERE item_id = %s"

    # 1. The need date cannot be before the request date
    r = create_purchase_request(error_lang, today, today - dt.timedelta(days=1), [request_line(i1["id"], 1, main)])
    expect_problem(r, 422, "MM-E-551")
    assert _count(db, item_lines_sql, i1["id"]) == 2

    # 2. Open request lines of V1: R1 line 1 (5 left) and R2 line 1 (3 left); R1 line 2 wishes V2
    rows = expect(api.get(OPEN_REQUEST_LINES, params={"vendorId": v1["id"]}), 200)
    offered = {row["purchaseRequestLineId"]: row for row in rows}
    assert dec(offered[r1_line1["id"]]["remainingQty"]) == 5
    assert dec(offered[r2_line1["id"]]["remainingQty"]) == 3
    assert r1_line2["id"] not in offered

    # 3. P1 of V1 takes R1 line 1 x 5 and R2 line 1 x 2
    p1 = expect(order_from_requests(api, v1["id"], today, [(r1_line1, 5), (r2_line1, 2)]), 201)
    p1_links_sql = f"{po_links_sql} AND purchase_order_id = %s"
    assert _count(db, p1_links_sql, r1_line1["id"], p1["id"]) == 1
    assert _count(db, p1_links_sql, r2_line1["id"], p1["id"]) == 1
    assert _ordered_qty(db, r1_line1["id"]) == 5
    assert _ordered_qty(db, r2_line1["id"]) == 2

    # 4. R2 is PO with 1 left
    r2 = get_purchase_request(api, r2["id"])
    assert r2["status"] == "PO"
    assert dec(r2["lines"][0]["remainingQty"]) == 1

    # 5. An ordered line of R1 cannot be deleted
    r1 = get_purchase_request(api, r1["id"])
    r = error_lang.put(f"{PURCHASE_REQUESTS}/{r1['id']}", json=pr_update_request(r1, [r1["lines"][1]]))
    expect_problem(r, 422, "MM-E-556")
    stored = _one(db, "SELECT qty, ordered_qty FROM mm_purchase_request_line WHERE id = %s", r1_line1["id"])
    assert stored == {"qty": 5, "ordered_qty": 5}

    # 6. Close R2
    expect(api.post(f"{PURCHASE_REQUESTS}/{r2['id']}/close", json={"updatedAt": r2["updatedAt"]}), 200)
    assert _request_status(db, r2["id"]) == "CL"

    # 7. A closed request gives no more: P2 of V1 cannot take R2 line 1 x 1
    r = order_from_requests(error_lang, v1["id"], today, [(r2_line1, 1)])
    expect_problem(r, 422, "MM-E-554")
    assert _count(db, po_links_sql, r2_line1["id"]) == 1

    # 8. Deleting P1 gives the ordered quantities back; R2 stays closed (only the user reopens it, MM-BR-553)
    expect(api.delete(f"{PURCHASE_ORDERS}/{p1['id']}", params={"updatedAt": p1["updatedAt"]}), 204)
    assert _ordered_qty(db, r1_line1["id"]) == 0
    assert _ordered_qty(db, r2_line1["id"]) == 0
    assert _request_status(db, r2["id"]) == "CL"

    # 9. R1 is OP again
    assert get_purchase_request(api, r1["id"])["status"] == "OP"
