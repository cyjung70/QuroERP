"""SD-TS-014: sales order numbers given at the same time are all different, and a saved AR receipt line cannot change.

Not serial: it changes no company-wide setting. No country marker: tax code NONE, whole amounts, service items only.
Errors are checked in ko and en (error_lang) by code. DB checks are SELECT only. That a failed save uses no number is
checked by xUnit (SD-UT-006): other tests running at the same time take numbers too.
"""

from __future__ import annotations

import asyncio
import re
from typing import Any

import httpx
import psycopg
import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    AR_RECEIPTS,
    SALES_ORDERS,
    company_today,
    create_ar_receipt,
    create_customer,
    create_direct_invoice,
    create_item,
    dec,
    describe,
    expect,
    expect_problem,
    get_ar_receipt,
    num,
    tax_code_id,
    unique_key,
)

CONCURRENT_ORDERS = 20
# A customer id no company has
MISSING_CUSTOMER_ID = 9_000_000_000_000


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _seqs(db: psycopg.Connection, order_id: int) -> list[int]:
    with db.cursor() as cur:
        cur.execute("SELECT seq FROM sd_sales_order_line WHERE sales_order_id = %s ORDER BY seq", (order_id,))
        return [row[0] for row in cur.fetchall()]


def _order_request(customer_id: int, today, sv_id: int, tax_id: int) -> dict[str, Any]:
    """Customer C, today, three lines of SV 1 x 10 (SD-TS-014 step 1)."""
    line = {"itemId": sv_id, "soQty": 1, "soPrc": 10, "taxCodeId": tax_id}
    return {
        "customerId": customer_id,
        "soDt": today.isoformat(),
        "lines": [dict(line) for _ in range(3)],
        "updatePriceLevel": False,
    }


async def _post_at_once(api: ApiClient, path: str, request: dict[str, Any], count: int) -> list[httpx.Response]:
    """The same POST `count` times in parallel, with the admin token and language of `api`."""
    async with httpx.AsyncClient(base_url=str(api.base_url), headers=api.headers, timeout=api.timeout) as client:
        return await asyncio.gather(*(client.post(path, json=request) for _ in range(count)))


@pytest.fixture
def masters(api: ApiClient, run_id: str, base_codes: dict[str, list[str]]) -> dict[str, Any]:
    """Customer C (tax code NONE) and service item SV."""
    no_tax = tax_code_id(api)
    customer = create_customer(api, f"{unique_key(run_id)}C", no_tax)
    sv = create_item(api, f"{unique_key(run_id)}S", base_codes["ITEM_CLASS"][0], "SERVICE")
    return {"customer": customer, "sv": sv, "no_tax": no_tax, "today": company_today(api)}


@pytest.mark.api
@pytest.mark.ts("SD-TS-014")
@pytest.mark.br("SD-BR-006")
def test_concurrent_sales_orders_get_distinct_numbers_and_line_seqs(api, db, error_lang, masters):
    customer, sv, today, no_tax = masters["customer"], masters["sv"], masters["today"], masters["no_tax"]
    request = _order_request(customer["id"], today, sv["id"], no_tax)
    pattern = re.compile(rf"^SO{today.strftime('%y%m')}\d{{6}}$")

    # 1. 20 orders sent at the same time: all saved, all numbers different, each with lines 1, 2, 3
    responses = asyncio.run(_post_at_once(api, SALES_ORDERS, request, CONCURRENT_ORDERS))
    orders = [expect(r, 201) for r in responses]
    numbers = [o["soNo"] for o in orders]
    assert len(set(numbers)) == CONCURRENT_ORDERS, f"Repeated numbers: {sorted(numbers)}"
    for number in numbers:
        assert pattern.match(number), f"{number} is not SO + yymm + 6 digits"
    for order in orders:
        assert _seqs(db, order["id"]) == [1, 2, 3], order["soNo"]

    # 2. A save that fails makes no order
    bad = dict(request, customerId=MISSING_CUSTOMER_ID)
    r = error_lang.post(SALES_ORDERS, json=bad)
    assert r.status_code == 422, describe(r)
    assert _count(db, "SELECT count(*) FROM sd_sales_order WHERE customer_id = %s", MISSING_CUSTOMER_ID) == 0

    # 3. The next order gets a number none of the 20 has
    order = expect(api.post(SALES_ORDERS, json=request), 201)
    assert order["soNo"] not in numbers
    assert pattern.match(order["soNo"]), f"{order['soNo']} is not SO + yymm + 6 digits"


@pytest.mark.api
@pytest.mark.ts("SD-TS-014")
@pytest.mark.br("SD-BR-706")
def test_changed_saved_receipt_line_rejected(api, db, error_lang, masters):
    customer, sv, today, no_tax = masters["customer"], masters["sv"], masters["today"], masters["no_tax"]
    invoice = expect(create_direct_invoice(api, customer["id"], today, [(sv["id"], 1, 100)], no_tax), 201)
    receipt = expect(create_ar_receipt(api, customer["id"], today, 100, [(invoice["id"], 40, 0)]), 201)
    receipt = get_ar_receipt(api, receipt["id"])

    # 4. The saved line of D changes from 40 to 60: refused, not ignored
    request = {
        "customerId": receipt["customerId"],
        "clsDt": receipt["clsDt"],
        "payMethod": receipt["payMethod"],
        "currencyCode": receipt["currencyCode"],
        "exchangeRate": num(receipt["exchangeRate"]),
        "refNo": receipt["refNo"],
        "receiveAmt": num(receipt["receiveAmt"]),
        "remarks": receipt["remarks"],
        "lines": [
            {
                "id": line["id"],
                "salesInvoiceId": line["salesInvoiceId"],
                "clsAmt": 60 if line["salesInvoiceId"] == invoice["id"] else num(line["clsAmt"]),
                "dcAmt": num(line["dcAmt"]),
            }
            for line in receipt["lines"]
        ],
        "updatedAt": receipt["updatedAt"],
    }
    expect_problem(error_lang.put(f"{AR_RECEIPTS}/{receipt['id']}", json=request), 422, "SD-E-706")

    with db.cursor() as cur:
        cur.execute("SELECT cls_amt FROM sd_ar_clear WHERE ar_receipt_id = %s", (receipt["id"],))
        assert [dec(row[0]) for row in cur.fetchall()] == [40]
        cur.execute("SELECT bal_amt FROM sd_sales_invoice WHERE id = %s", (invoice["id"],))
        assert dec(cur.fetchone()[0]) == 60
