"""SD-TS-017: shipment input checks — importing order lines, qty and price, order lines mixed with direct lines, and the
shipment currency.

Not serial: it changes no company-wide setting (the rate of today is the same value the foreign currency scenarios use).
No country marker: tax code NONE and whole prices; only currency X follows QURO_COUNTRY (US -> KRW, KR -> USD).
Errors are checked in ko and en (error_lang) by code. DB checks are SELECT only.
"""

from __future__ import annotations

import re
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.config import Settings
from quro_tester.data import (
    SHIPMENTS,
    company_today,
    create_customer,
    create_goods_receipt,
    create_item,
    create_order_shipment,
    create_sales_order,
    create_stock_item,
    create_vendor,
    dec,
    ensure_currency_in_use,
    ensure_exchange_rate,
    expect,
    expect_problem,
    get_item,
    get_sales_invoice,
    get_sales_order,
    get_shipment,
    num,
    receipt_line,
    shipment_update_request,
    tax_code_id,
    unique_key,
    warehouse_id,
)

OPEN_ORDER_LINES = f"{SHIPMENTS}/open-order-lines"
SHIP_NO = re.compile(r"^SH\d{7}$")

# Currency X: in use but not the base currency, with a rate of today (SD-TS-008/009 "사전 데이터", same rates)
CURRENCY_X = {
    "US": ("KRW", "KR", "Korean Won", Decimal("0.0007407407")),
    "KR": ("USD", "US", "US Dollar", Decimal(1350)),
}

# Order header values a shipment copies (SD-BR-172): rep, ship via and ship-to
ORDER_DEFAULTS = (
    "rep",
    "shipVia",
    "shipName",
    "shipAddr1",
    "shipAddr2",
    "shipCity",
    "shipState",
    "shipZipCode",
    "shipCountry",
    "shipPhone",
)


def _rows(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _open_orders(api: ApiClient, customer_id: int) -> list[dict[str, Any]]:
    return expect(api.get(OPEN_ORDER_LINES, params={"customerId": customer_id}), 200)


def _remaining(order: dict[str, Any]) -> dict[int, Decimal]:
    return {line["itemId"]: dec(line["remainingQty"]) for line in order["lines"]}


def _order_line(line: dict[str, Any], qty: int, warehouse: int) -> dict[str, Any]:
    """A shipment line from an order line as read; the price is not sent, so it is the order's (SD-BR-172)."""
    return {"itemId": line["itemId"], "warehouseId": warehouse, "shipQty": num(qty), "salesOrderLineId": line["id"]}


def _direct_line(item_id: int, qty: int, prc: int, warehouse: int) -> dict[str, Any]:
    """A line entered directly; the tax code is not sent, so it is the line default (SD-BR-173, BC-BR-542)."""
    return {"itemId": item_id, "warehouseId": warehouse, "shipQty": num(qty), "shipPrc": num(prc)}


def _post_shipment(
    api: ApiClient, customer_id: int, data: dict[str, Any], lines: list[dict[str, Any]], **header: Any
) -> Any:
    request: dict[str, Any] = {
        "customerId": customer_id,
        "shipDt": data["today"].isoformat(),
        "warehouseId": data["main"],
        "lines": lines,
    }
    request.update(header)
    return api.post(SHIPMENTS, json=request)


@pytest.fixture
def data(api: ApiClient, settings: Settings, run_id: str, base_codes: dict[str, list[str]]) -> dict[str, Any]:
    """SD-TS-017 "사전 데이터": customers C, C2, item I (20 at 5), service item SV, orders O1, O2 (shipped), O3."""
    key = unique_key(run_id)
    today = company_today(api)
    no_tax = tax_code_id(api)
    main = warehouse_id(api)

    code, country, name, rate = CURRENCY_X[settings.country]
    ensure_currency_in_use(api, code, country, name)
    ensure_exchange_rate(api, code, today, rate)

    vendor = create_vendor(api, f"{key}V", no_tax)
    c = create_customer(api, f"{key}C", no_tax)
    c2 = create_customer(api, f"{key}D", no_tax)
    item = create_stock_item(api, f"{key}I", base_codes["ITEM_CLASS"][0])
    service = create_item(api, f"{key}S", base_codes["ITEM_CLASS"][0], "SERVICE")
    expect(create_goods_receipt(api, vendor["id"], today, main, [receipt_line(item["id"], 20, 5, main)]), 201)

    o1 = expect(create_sales_order(api, c["id"], today, [(item["id"], 10, 30), (service["id"], 2, 50)], no_tax), 201)
    o2 = expect(create_sales_order(api, c["id"], today, [(item["id"], 3, 30)], no_tax), 201)
    expect(create_order_shipment(api, c["id"], today, main, [(o2["lines"][0], 3)]), 201)
    assert get_sales_order(api, o2["id"])["status"] == "CL"
    o3 = expect(create_sales_order(api, c2["id"], today, [(item["id"], 1, 30)], no_tax), 201)
    assert dec(get_item(api, item["id"])["onhandQty"]) == 17

    return {
        "today": today,
        "main": main,
        "no_tax": no_tax,
        "currency_x": code,
        "customer": c,
        "item": item,
        "service": service,
        "o1": get_sales_order(api, o1["id"]),
        "o2": o2,
        "o3": o3,
    }


@pytest.mark.api
@pytest.mark.ts("SD-TS-017")
@pytest.mark.br("BC-BR-542")
@pytest.mark.br("SD-BR-161")
@pytest.mark.br("SD-BR-162")
@pytest.mark.br("SD-BR-163")
@pytest.mark.br("SD-BR-164")
@pytest.mark.br("SD-BR-165")
@pytest.mark.br("SD-BR-167")
@pytest.mark.br("SD-BR-170")
@pytest.mark.br("SD-BR-171")
@pytest.mark.br("SD-BR-172")
@pytest.mark.br("SD-BR-173")
def test_shipment_input_order_import_mixed_lines_and_currency(api, db, error_lang, data):
    main, no_tax, customer = data["main"], data["no_tax"], data["customer"]
    item, service, o1 = data["item"], data["service"], data["o1"]
    o1_item_line, o1_service_line = o1["lines"]
    c_id = customer["id"]

    # 1. Order import: only O1's two lines with the order header defaults; O2 (CL) and O3 (another customer) are absent
    orders = _open_orders(api, c_id)
    so_nos = {order["soNo"] for order in orders}
    assert o1["soNo"] in so_nos
    assert data["o2"]["soNo"] not in so_nos
    assert data["o3"]["soNo"] not in so_nos
    open_o1 = next(order for order in orders if order["soNo"] == o1["soNo"])
    assert len(open_o1["lines"]) == 2
    assert _remaining(open_o1) == {item["id"]: 10, service["id"]: 2}
    for name in ORDER_DEFAULTS:
        assert open_o1[name] == o1[name], name

    def counts() -> tuple[int, int, int]:
        return (
            _count(db, "SELECT count(*) FROM sd_shipment WHERE customer_id = %s", c_id),
            _count(db, "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s", c_id),
            _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s AND mov_type = 'DN'", item["id"]),
        )

    # Only O2's shipment, its invoice and its stock movement so far
    before = counts()
    assert before == (1, 1, 1)

    # 2. Qty 0 on an order line
    lines = [_order_line(o1_item_line, 0, main)]
    expect_problem(_post_shipment(error_lang, c_id, data, lines), 422, "SD-E-161")
    assert counts() == before

    # 3. Price 0 on a direct line
    lines = [_direct_line(service["id"], 1, 0, main)]
    expect_problem(_post_shipment(error_lang, c_id, data, lines), 422, "SD-E-161")
    assert counts() == before

    # 4. Currency X with an order line: the shipment currency is the order's (SD-BR-170)
    mixed = [
        _order_line(o1_item_line, 4, main),
        _direct_line(item["id"], 2, 25, main),
        _direct_line(service["id"], 1, 40, main),
    ]
    r = _post_shipment(error_lang, c_id, data, mixed, currencyCode=data["currency_x"])
    expect_problem(r, 422, "SD-E-170")
    assert counts() == before

    # 5. The same lines without a currency: shipment H with its invoice
    h = expect(_post_shipment(api, c_id, data, mixed), 201)
    assert SHIP_NO.match(h["shipNo"]), h["shipNo"]
    assert h["salesInvoiceId"] is not None
    assert h["salesInvoiceNo"]
    invoice = get_sales_invoice(api, h["salesInvoiceId"])
    invoice_lines = sorted(invoice["lines"], key=lambda line: line["seq"])
    assert [dec(line["dnPrc"]) for line in invoice_lines] == [30, 25, 40]
    assert dec(invoice["totDnAmt"]) == 210
    assert [line["taxCodeId"] for line in invoice_lines] == [no_tax, no_tax, no_tax]

    ship_lines = _rows(
        db, "SELECT seq, sales_order_line_id FROM sd_shipment_line WHERE shipment_id = %s ORDER BY seq", h["id"]
    )
    assert [row["sales_order_line_id"] for row in ship_lines] == [o1_item_line["id"], None, None]
    moves = _rows(
        db,
        "SELECT item_id, qty, prc, mov_type FROM mm_goods_movement WHERE ref_key = %s ORDER BY id",
        h["shipNo"],
    )
    assert [(row["item_id"], row["qty"], row["mov_type"]) for row in moves] == [
        (item["id"], -4, "DN"),
        (item["id"], -2, "DN"),
    ]
    assert [row["prc"] for row in moves] == [5, 5]
    assert dec(get_item(api, item["id"])["onhandQty"]) == 11
    so_lines = _rows(db, "SELECT id, ship_qty FROM sd_sales_order_line WHERE sales_order_id = %s", o1["id"])
    shipped = {row["id"]: row["ship_qty"] for row in so_lines}
    assert shipped == {o1_item_line["id"]: 4, o1_service_line["id"]: 0}
    assert _rows(db, "SELECT status FROM sd_sales_order WHERE id = %s", o1["id"])[0]["status"] == "RE"

    # 6. The direct line of I does not count against O1
    open_o1 = next(order for order in _open_orders(api, c_id) if order["soNo"] == o1["soNo"])
    assert _remaining(open_o1) == {item["id"]: 6, service["id"]: 2}

    # 7. A saved direct line cannot be changed (SD-BR-171)
    saved = get_shipment(api, h["id"])
    request = shipment_update_request(saved)
    direct_i = next(line for line in request["lines"] if line["itemId"] == item["id"] and not line["salesOrderLineId"])
    direct_i["shipQty"] = 3
    expect_problem(error_lang.put(f"{SHIPMENTS}/{h['id']}", json=request), 422, "SD-E-107")
    line2 = _rows(db, "SELECT ship_qty FROM sd_shipment_line WHERE shipment_id = %s AND seq = 2", h["id"])
    assert [row["ship_qty"] for row in line2] == [2]
    assert _count(db, "SELECT count(*) FROM mm_goods_movement WHERE ref_key = %s", h["shipNo"]) == 2
