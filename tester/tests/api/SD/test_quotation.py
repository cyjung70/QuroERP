"""SD-TS-019: a quotation converts to sales orders in parts, an expired quotation cannot be taken, a converted quotation
cannot be lost, and deleting a sales order gives the converted quantity back.

Not serial: it changes no company-wide setting. No country marker: tax code NONE and whole prices. Dates come from the
run date (company time zone), so the expired quotation is expired on any day. Errors are checked in ko and en
(error_lang) by code. DB checks are SELECT only.
"""

from __future__ import annotations

import datetime as dt
import re
import uuid
from typing import Any

import httpx
import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    SALES_ORDERS,
    company_today,
    create_customer,
    create_stock_item,
    dec,
    expect,
    expect_problem,
    num,
    tax_code_id,
    unique_key,
)

QUOTATIONS = "/api/sd/quotations"
OPEN_QUOTATION_LINES = f"{SALES_ORDERS}/open-quotation-lines"
SALES_PRICES = "/api/bc/sales-prices"


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any] | None:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchone()


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _converted_qty(db: psycopg.Connection, line_id: int) -> Any:
    return _one(db, "SELECT converted_qty FROM sd_quotation_line WHERE id = %s", line_id)["converted_qty"]


def _linked_order_lines(db: psycopg.Connection, quotation_line_id: int) -> int:
    return _count(db, "SELECT count(*) FROM sd_sales_order_line WHERE quotation_line_id = %s", quotation_line_id)


def create_quotation(
    api: ApiClient,
    customer_id: int,
    quotation_dt: dt.date,
    valid_to: dt.date | None,
    item_id: int,
    qty: int,
    prc: int,
    tax_id: int,
) -> httpx.Response:
    """POST a quotation with one line (no discount). valid_to None takes the default, quotation date + 30 days."""
    request = {
        "customerId": customer_id,
        "quotationDt": quotation_dt.isoformat(),
        "validTo": None if valid_to is None else valid_to.isoformat(),
        "lines": [{"itemId": item_id, "qty": num(qty), "prc": num(prc), "dcCd": "", "taxCodeId": tax_id}],
    }
    return api.post(QUOTATIONS, json=request)


def get_quotation(api: ApiClient, quotation_id: int) -> dict[str, Any]:
    return expect(api.get(f"{QUOTATIONS}/{quotation_id}"), 200)


def quotation_update_request(quotation: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read quotation: the header as read and every line unchanged with its id."""
    header = [
        "customerId",
        "quotationDt",
        "validTo",
        "currencyCode",
        "shipName",
        "shipAddr1",
        "shipAddr2",
        "shipCity",
        "shipState",
        "shipZipCode",
        "shipCountry",
        "shipPhone",
        "remarks",
        "taxIncluded",
        "updatedAt",
    ]
    request: dict[str, Any] = {name: quotation[name] for name in header}
    request["exchangeRate"] = num(quotation["exchangeRate"])
    request["lines"] = [
        {
            "id": line["id"],
            "itemId": line["itemId"],
            "itemName": line["itemName"],
            "qty": num(line["qty"]),
            "prc": num(line["prc"]),
            "dcCd": line["dcCd"] or "",
            "taxCodeId": line["taxCodeId"],
        }
        for line in quotation["lines"]
    ]
    request.update(changes)
    return request


def order_from_quotation(
    api: ApiClient, customer_id: int, so_dt: dt.date, line: dict[str, Any], qty: int
) -> httpx.Response:
    """POST a sales order with one line taken from a quotation line (SD-BR-657): no price, it comes from the line."""
    request = {
        "customerId": customer_id,
        "soDt": so_dt.isoformat(),
        "lines": [{"itemId": line["itemId"], "soQty": num(qty), "quotationLineId": line["id"]}],
        "updatePriceLevel": False,
    }
    return api.post(SALES_ORDERS, json=request)


@pytest.fixture
def quotation_masters(api: ApiClient, run_id: str, base_codes: dict[str, list[str]]) -> dict[str, Any]:
    """Customer C (tax code NONE, no discount status, price level L), item I (L price 30), expired quotation Q2.

    Q2: quotation date today - 40, valid to today - 10, I qty 1 x 30.
    """
    key = unique_key(run_id)
    today = company_today(api)
    no_tax = tax_code_id(api)
    item = create_stock_item(api, key, base_codes["ITEM_CLASS"][0])
    level = f"L{uuid.uuid4().hex[:6].upper()}"
    row = {"id": None, "itemCd": item["itemCd"], "salesPrc": 30, "updatedAt": None}
    expect(
        api.post(
            f"{SALES_PRICES}/batch", params={"priceLevel": level}, json={"added": [row], "updated": [], "deleted": []}
        ),
        200,
    )
    customer = create_customer(api, f"{key}C", no_tax, priceLevel=level)
    q2 = expect(
        create_quotation(
            api, customer["id"], today - dt.timedelta(days=40), today - dt.timedelta(days=10), item["id"], 1, 30, no_tax
        ),
        201,
    )
    return {"today": today, "no_tax": no_tax, "item": item, "customer": customer, "q2": q2}


@pytest.mark.api
@pytest.mark.ts("SD-TS-019")
@pytest.mark.br("SD-BR-651")
@pytest.mark.br("SD-BR-652")
@pytest.mark.br("SD-BR-653")
@pytest.mark.br("SD-BR-654")
@pytest.mark.br("SD-BR-655")
@pytest.mark.br("SD-BR-656")
@pytest.mark.br("SD-BR-657")
@pytest.mark.br("SD-BR-658")
def test_quotation_converts_in_parts_expires_and_gives_back_converted_qty(
    api, db, error_lang, run_id, quotation_masters
):
    today, no_tax = quotation_masters["today"], quotation_masters["no_tax"]
    item, customer, q2 = quotation_masters["item"], quotation_masters["customer"], quotation_masters["q2"]
    q2_line = q2["lines"][0]

    # 1. Q1: today, valid-to empty, I qty 10 x 25 -> number QT + yymm + 6 digits, valid to today + 30, total 250
    q1 = expect(create_quotation(api, customer["id"], today, None, item["id"], 10, 25, no_tax), 201)
    assert re.fullmatch(rf"QT{today:%y%m}\d{{6}}", q1["quotationNo"]), q1["quotationNo"]
    assert q1["validTo"] == (today + dt.timedelta(days=30)).isoformat()
    assert dec(q1["totAmt"]) == 250
    assert q1["status"] == "OP"
    q1_line = q1["lines"][0]
    # A quotation moves no stock
    assert _count(db, "SELECT count(*) FROM mm_goods_movement WHERE ref_key = %s", q1["quotationNo"]) == 0
    assert _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s", item["id"]) == 0

    # 2. Open quotation lines of C in the document currency: Q1 line left 10 at 25, expired Q2 is not offered
    params = {"customerId": customer["id"], "currencyCode": q1["currencyCode"]}
    rows = expect(api.get(OPEN_QUOTATION_LINES, params=params), 200)
    offered = {row["quotationLineId"]: row for row in rows}
    assert q1_line["id"] in offered
    assert dec(offered[q1_line["id"]]["remainingQty"]) == 10
    assert dec(offered[q1_line["id"]]["prc"]) == 25
    assert q2_line["id"] not in offered

    # 3. O1 takes 4 of the Q1 line at the quotation price 25, not the price level's 30
    o1 = expect(order_from_quotation(api, customer["id"], today, q1_line, 4), 201)
    o1_line = o1["lines"][0]
    assert dec(o1_line["soPrc"]) == 25
    assert o1_line["quotationLineId"] == q1_line["id"]
    stored = _one(db, "SELECT quotation_line_id FROM sd_sales_order_line WHERE id = %s", o1_line["id"])
    assert stored["quotation_line_id"] == q1_line["id"]
    assert _converted_qty(db, q1_line["id"]) == 4

    # 4. The line qty cannot go below the converted qty 4
    q1 = get_quotation(api, q1["id"])
    request = quotation_update_request(q1)
    request["lines"][0]["qty"] = 3
    expect_problem(error_lang.put(f"{QUOTATIONS}/{q1['id']}", json=request), 422, "SD-E-656")
    assert _one(db, "SELECT qty FROM sd_quotation_line WHERE id = %s", q1_line["id"])["qty"] == 10

    # 5. O2 cannot take 7: only 6 are left
    r = order_from_quotation(error_lang, customer["id"], today, q1_line, 7)
    problem = expect_problem(r, 422, "SD-E-657")
    assert q1["quotationNo"] in [str(a) for a in problem.get("args") or []]
    assert _linked_order_lines(db, q1_line["id"]) == 1

    # 6. O2 takes the 6 left
    o2 = expect(order_from_quotation(api, customer["id"], today, q1_line, 6), 201)
    assert _converted_qty(db, q1_line["id"]) == 10

    # 7. Every line fully converted: the quotation shows CV, the stored status stays OP
    q1 = get_quotation(api, q1["id"])
    assert q1["status"] == "CV"
    assert _one(db, "SELECT status FROM sd_quotation WHERE id = %s", q1["id"])["status"] == "OP"

    # 8. A converted quotation cannot be marked lost
    r = error_lang.post(f"{QUOTATIONS}/{q1['id']}/lost", json={"reason": run_id, "updatedAt": q1["updatedAt"]})
    expect_problem(r, 422, "SD-E-655")
    assert _one(db, "SELECT status, lost_reason FROM sd_quotation WHERE id = %s", q1["id"]) == {
        "status": "OP",
        "lost_reason": None,
    }

    # 9. Deleting O2 gives its 6 back
    expect(api.delete(f"{SALES_ORDERS}/{o2['id']}", params={"updatedAt": o2["updatedAt"]}), 204)
    assert _converted_qty(db, q1_line["id"]) == 4

    # 10. Q1 is OP again with 6 left
    q1 = get_quotation(api, q1["id"])
    assert q1["status"] == "OP"
    assert dec(q1["lines"][0]["remainingQty"]) == 6

    # 11. The expired Q2 cannot be taken
    q2 = get_quotation(api, q2["id"])
    assert q2["status"] == "EX"
    r = order_from_quotation(error_lang, customer["id"], today, q2_line, 1)
    problem = expect_problem(r, 422, "SD-E-657")
    assert q2["quotationNo"] in [str(a) for a in problem.get("args") or []]
    assert _linked_order_lines(db, q2_line["id"]) == 0
    assert _converted_qty(db, q2_line["id"]) == 0
