"""US Sales Tax: the rate of the document date, tax allocated over lines, non-taxable items and exemption certificates.

Scenario SD-TS-006 (tester/docs/scenarios/SD/). Runs only on a US test DB. Expected tax and totals are the scenario
document's values as constants; the test does not compute them again. The PDF step checks only status and Content-Type.
"""

from __future__ import annotations

import datetime as dt
import uuid
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    CUSTOMERS,
    ITEMS,
    SALES_INVOICES,
    SALES_ORDERS,
    SHIPMENTS,
    create_customer,
    create_sales_tax_code,
    create_tax_area,
    dec,
    expect,
    expect_problem,
    get_sales_invoice,
    get_shipment,
    num,
    tax_code_ids,
)

STATE = "CA"
OLD_RATE = Decimal("8.0000")
NEW_RATE = Decimal("8.2500")

# Step 1: the order of yesterday at 8%
SO_LINE_SUPPLY = [Decimal("59.97"), Decimal("40.05")]
SO_LINE_TAX = [Decimal("4.80"), Decimal("3.20")]
SO_SUPPLY, SO_TAX, SO_TOTAL = Decimal("100.02"), Decimal("8.00"), Decimal("108.02")
# Step 2: the invoice made with the shipment of today, at 8.25%
INV_LINE_TAX = [Decimal("4.95"), Decimal("3.30"), Decimal("0")]
INV_SUPPLY, INV_TAX, INV_TOTAL = Decimal("110.02"), Decimal("8.25"), Decimal("118.27")
# Steps 3 and 4: S1 19.99 exempt, then taxed with only an expired certificate
EXEMPT_TOTAL = Decimal("19.99")
EXPIRED_TAX, EXPIRED_TOTAL = Decimal("1.65"), Decimal("21.64")


def _rows(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _invoice_count(db: psycopg.Connection, customer_id: int) -> int:
    return _count(db, "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s", customer_id)


def _cert_no(db: psycopg.Connection, invoice_id: int) -> str | None:
    rows = _rows(db, "SELECT tax_exemption_cert_no FROM sd_sales_invoice WHERE id = %s", invoice_id)
    assert len(rows) == 1
    return rows[0]["tax_exemption_cert_no"]


def _item(api: ApiClient, code: str, item_class: str, item_type: str, taxable: bool) -> dict[str, Any]:
    request = {
        "itemCd": code,
        "itemName": f"{code} ITEM",
        "itemType": item_type,
        "itemClass": item_class,
        "taxable": taxable,
    }
    return expect(api.post(ITEMS, json=request), 201)


def _put_exemption(api: ApiClient, customer_id: int, cert_no: str, valid_to: dt.date) -> None:
    row = {"certificateNo": cert_no, "stateCode": STATE, "validTo": valid_to.isoformat()}
    request = {"added": [row], "updated": [], "deleted": []}
    expect(api.put(f"{CUSTOMERS}/{customer_id}/tax-exemptions", json=request), 200)


def _service_invoice(api: ApiClient, customer_id: int, dn_dt: dt.date, item_id: int, **line_extra: Any):
    """POST an invoice of one direct S1 line, 1 x 19.99, without a tax code (the default)."""
    line: dict[str, Any] = {"itemId": item_id, "dnQty": 1, "dnPrc": num("19.99")}
    line.update(line_extra)
    request = {"customerId": customer_id, "dnDt": dn_dt.isoformat(), "lines": [line], "updateCustomerShipTo": False}
    return api.post(SALES_INVOICES, json=request)


def _direct_shipment(
    api: ApiClient, customer_id: int, ship_dt: dt.date, warehouse_id: int, item_id: int
) -> tuple[dict[str, Any], dict[str, Any]]:
    """POST a shipment of one direct line, 1 x 19.99, and GET the invoice made with it (step 7)."""
    line = {"itemId": item_id, "warehouseId": warehouse_id, "shipQty": 1, "shipPrc": num("19.99")}
    request = {"customerId": customer_id, "shipDt": ship_dt.isoformat(), "warehouseId": warehouse_id, "lines": [line]}
    saved = expect(api.post(SHIPMENTS, json=request), 201)
    shipment = get_shipment(api, saved["id"])
    assert shipment["salesInvoiceId"] is not None
    return saved, get_sales_invoice(api, shipment["salesInvoiceId"])


@pytest.fixture
def us_tax(api, sd, data_key) -> dict[str, Any]:
    """Tax area A (CA, 8% from 2000-01-01, 8.25% from today) and its SALES_TAX code T ("사전 데이터" 1-2)."""
    area = create_tax_area(api, f"{data_key}A", STATE, [(dt.date(2000, 1, 1), OLD_RATE), (sd.today, NEW_RATE)])
    # Tax codes are 10 characters at most: T + 6 random characters, unique for each run of the test
    code = f"T{uuid.uuid4().hex[:6].upper()}"
    return {"area_id": area["id"], "code": code, "id": create_sales_tax_code(api, code, area["id"])}


@pytest.mark.scenario
@pytest.mark.country("US")
@pytest.mark.ts("SD-TS-006")
@pytest.mark.br("BC-BR-421")
@pytest.mark.br("BC-BR-513")
@pytest.mark.br("BC-BR-525")
@pytest.mark.br("BC-BR-541")
@pytest.mark.br("BC-BR-542")
@pytest.mark.br("BC-BR-543")
@pytest.mark.br("BC-BR-545")
@pytest.mark.br("BC-BR-547")
@pytest.mark.br("SD-BR-032")
@pytest.mark.br("SD-BR-132")
@pytest.mark.br("SD-BR-133")
@pytest.mark.br("SD-BR-135")
def test_sales_tax_rate_of_document_date_non_taxable_items_and_exemption_certificates(
    api, db, error_lang, sd, data_key, base_codes, receive, us_tax
):
    today = sd.today
    yesterday = today - dt.timedelta(days=1)
    item_class = base_codes["ITEM_CLASS"][0]
    codes = tax_code_ids(api)
    code_of = {v: k for k, v in codes.items()}

    customers = {
        name: create_customer(api, f"{data_key}{name}", us_tax["id"], shipState=STATE, state=STATE)
        for name in ("C1", "C2", "C3")
    }
    _put_exemption(api, customers["C2"]["id"], "EX-C2", today + dt.timedelta(days=365))
    _put_exemption(api, customers["C3"]["id"], "EX-C3", yesterday)
    i1 = _item(api, f"{data_key}I1", item_class, "INVENTORY", True)
    i2 = _item(api, f"{data_key}I2", item_class, "INVENTORY", True)
    i3 = _item(api, f"{data_key}I3", item_class, "INVENTORY", False)
    s1 = _item(api, f"{data_key}S1", item_class, "SERVICE", True)
    receive((i1["id"], 10, 5), (i2["id"], 10, 5), (i3["id"], 10, 5))
    c1 = customers["C1"]["id"]

    # 1. Order of yesterday, tax code not sent (the customer's T): the rate of yesterday, 8%
    so_request = {
        "customerId": c1,
        "soDt": yesterday.isoformat(),
        "lines": [
            {"itemId": i1["id"], "soQty": 3, "soPrc": num("19.99")},
            {"itemId": i2["id"], "soQty": 1, "soPrc": num("40.05")},
        ],
        "updatePriceLevel": False,
        "updateCustomerShipTo": False,
    }
    so = expect(api.post(SALES_ORDERS, json=so_request), 201)
    so_lines = sorted(so["lines"], key=lambda line: line["seq"])
    assert [dec(line["supplyAmt"]) for line in so_lines] == SO_LINE_SUPPLY
    assert [dec(line["taxAmt"]) for line in so_lines] == SO_LINE_TAX
    assert dec(so["supplyAmt"]) == SO_SUPPLY
    assert dec(so["taxAmt"]) == SO_TAX
    assert dec(so["totSoAmt"]) == SO_TOTAL

    # 2. Shipment of today: both order lines and a direct I3 line; its invoice is taxed again at today's 8.25%
    main = sd.main_warehouse_id
    ship_request = {
        "customerId": c1,
        "shipDt": today.isoformat(),
        "warehouseId": main,
        "lines": [
            {
                "itemId": line["itemId"],
                "warehouseId": main,
                "shipQty": num(line["soQty"]),
                "salesOrderLineId": line["id"],
            }
            for line in so_lines
        ]
        + [{"itemId": i3["id"], "warehouseId": main, "shipQty": 2, "shipPrc": num("5.00")}],
    }
    shipment = expect(api.post(SHIPMENTS, json=ship_request), 201)
    shipment = get_shipment(api, shipment["id"])
    assert shipment["salesInvoiceId"] is not None
    invoice = get_sales_invoice(api, shipment["salesInvoiceId"])
    assert invoice["dnDt"] == today.isoformat()
    inv_lines = sorted(invoice["lines"], key=lambda line: line["seq"])
    assert [code_of[line["taxCodeId"]] for line in inv_lines] == [us_tax["code"], us_tax["code"], "EXEMPT"]
    assert [dec(line["taxAmt"]) for line in inv_lines] == INV_LINE_TAX
    assert dec(invoice["supplyAmt"]) == INV_SUPPLY
    assert dec(invoice["taxAmt"]) == INV_TAX
    assert dec(invoice["totDnAmt"]) == INV_TOTAL
    assert dec(invoice["balAmt"]) == INV_TOTAL
    areas = _rows(
        db,
        "SELECT DISTINCT tc.tax_area_id FROM sd_sales_invoice_line l JOIN bc_tax_code tc ON tc.id = l.tax_code_id"
        " WHERE l.sales_invoice_id = %s AND tc.tax_kind = 'SALES_TAX'",
        invoice["id"],
    )
    assert [row["tax_area_id"] for row in areas] == [us_tax["area_id"]]
    moves = _rows(db, "SELECT prc FROM mm_goods_movement WHERE ref_key = %s", shipment["shipNo"])
    assert moves
    assert all(m["prc"] == 5 for m in moves)  # the moving average cost, whatever the tax

    # 3. C2 has a valid CA certificate: the exempt code, no tax, the certificate number kept
    d3 = expect(_service_invoice(api, customers["C2"]["id"], today, s1["id"]), 201)
    assert [code_of[line["taxCodeId"]] for line in d3["lines"]] == ["EXEMPT"]
    assert dec(d3["taxAmt"]) == 0
    assert dec(d3["totDnAmt"]) == EXEMPT_TOTAL
    assert _cert_no(db, d3["id"]) == "EX-C2"

    # 4. C3 has only an expired certificate: a warning, taxed with the customer's T
    d4 = expect(_service_invoice(api, customers["C3"]["id"], today, s1["id"]), 201)
    assert d4.get("warnings"), "BC-W-525 warning expected"
    assert d4["warnings"][0]["code"] == "BC-W-525"
    assert [code_of[line["taxCodeId"]] for line in d4["lines"]] == [us_tax["code"]]
    assert dec(d4["taxAmt"]) == EXPIRED_TAX
    assert dec(d4["totDnAmt"]) == EXPIRED_TOTAL
    assert _cert_no(db, d4["id"]) is None

    # 5. The invoice of step 2 as PDF
    r = api.get(f"{SALES_INVOICES}/{invoice['id']}/print/sales-invoice.pdf")
    assert r.status_code == 200
    assert r.headers["content-type"].startswith("application/pdf")

    # 6. The tax amount cannot be entered
    before = _invoice_count(db, c1)
    r = _service_invoice(error_lang, c1, today, s1["id"], taxAmt=num("1.00"))
    expect_problem(r, 400, "BC-E-545")
    assert _invoice_count(db, c1) == before

    # 7. Shipments of today with one direct I1 line for C2 and C3: their invoices keep the certificate rules of 3 and 4
    s7_c2, inv_c2 = _direct_shipment(api, customers["C2"]["id"], today, main, i1["id"])
    assert s7_c2["warnings"] == []
    assert [code_of[line["taxCodeId"]] for line in inv_c2["lines"]] == ["EXEMPT"]
    assert [dec(line["taxAmt"]) for line in inv_c2["lines"]] == [Decimal("0")]
    assert _cert_no(db, inv_c2["id"]) == "EX-C2"

    s7_c3, inv_c3 = _direct_shipment(api, customers["C3"]["id"], today, main, i1["id"])
    assert s7_c3.get("warnings"), "BC-W-525 warning expected"
    assert s7_c3["warnings"][0]["code"] == "BC-W-525"
    assert s7_c3["warnings"][0]["args"] == [STATE]
    assert [code_of[line["taxCodeId"]] for line in inv_c3["lines"]] == [us_tax["code"]]
    assert [dec(line["taxAmt"]) for line in inv_c3["lines"]] == [EXPIRED_TAX]
    assert _cert_no(db, inv_c3["id"]) is None
