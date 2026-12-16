"""Foreign currency invoices and receipts: base currency amounts, exchange differences, currency mismatches refused.

Scenarios SD-TS-008 (a US company billing in KRW) and SD-TS-009 (a KR company billing in USD), in
tester/docs/scenarios/SD/.
Each runs only on a test DB of its country. Rates, totals and exchange differences are the scenario documents' values as
constants; the test does not compute them again. Stored amounts are checked only with SELECT on the test DB.
"""

from __future__ import annotations

from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.data import (
    LOCALIZATION,
    SHIPMENTS,
    create_ar_receipt,
    create_customer,
    create_direct_invoice,
    create_sales_order,
    dec,
    ensure_currency_in_use,
    ensure_exchange_rate,
    expect,
    expect_problem,
    get_sales_invoice,
    get_shipment,
    num,
    tax_code_id,
)


def _rows(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _value(db: psycopg.Connection, sql: str, *params: Any) -> Any:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _direct_shipment(api, customer_id: int, ship_dt, warehouse: int, item_id: int, qty: int, prc: str):
    """A shipment of one direct line; currency, rate and tax code are not sent (the defaults)."""
    request = {
        "customerId": customer_id,
        "shipDt": ship_dt.isoformat(),
        "warehouseId": warehouse,
        "lines": [{"itemId": item_id, "warehouseId": warehouse, "shipQty": qty, "shipPrc": num(prc)}],
    }
    return api.post(SHIPMENTS, json=request)


def _tot_base_amt(db: psycopg.Connection, invoice_id: int) -> Decimal:
    return _value(db, "SELECT tot_base_amt FROM sd_sales_invoice WHERE id = %s", invoice_id)


def _move_prices(db: psycopg.Connection, ship_no: str) -> list[Decimal]:
    return [row["prc"] for row in _rows(db, "SELECT prc FROM mm_goods_movement WHERE ref_key = %s", ship_no)]


def _fx_diff(db: psycopg.Connection, receipt_id: int) -> list[Decimal]:
    rows = _rows(db, "SELECT fx_diff_base_amt FROM sd_ar_clear WHERE ar_receipt_id = %s", receipt_id)
    return [row["fx_diff_base_amt"] for row in rows]


# SD-TS-008 ----------------------------------------------------------------------------------------------------

KRW_RATE = Decimal("0.0007407407")  # USD 1 = 1350 won
KRW_RECEIPT_RATE = Decimal("0.0007692308")  # USD 1 = 1300 won
KRW_TOTAL = Decimal(135000)
KRW_BASE_TOTAL = Decimal("100.00")
KRW_FX_DIFF = Decimal("3.85")
USD_TOTAL = Decimal("100.00")


@pytest.mark.scenario
@pytest.mark.country("US")
@pytest.mark.ts("SD-TS-008")
@pytest.mark.br("BC-BR-412")
@pytest.mark.br("BC-BR-413")
@pytest.mark.br("BC-BR-414")
@pytest.mark.br("BC-BR-421")
@pytest.mark.br("SD-BR-131")
@pytest.mark.br("SD-BR-135")
@pytest.mark.br("SD-BR-721")
@pytest.mark.br("SD-BR-722")
def test_krw_invoice_and_receipt_of_us_company_with_exchange_difference(
    api, db, error_lang, sd, data_key, new_item, receive, service_item
):
    today, main = sd.today, sd.main_warehouse_id
    ensure_currency_in_use(api, "KRW", "KR", "Korean Won")
    ensure_exchange_rate(api, "KRW", today, KRW_RATE)
    k = create_customer(api, f"{data_key}K", sd.no_tax_id, currencyCode="KRW")
    item = new_item("I", "INVENTORY")
    receive((item["id"], 10, 5))

    # 1. KRW shipment with the rate of today; its invoice keeps the currency and rate
    shipment = get_shipment(api, expect(_direct_shipment(api, k["id"], today, main, item["id"], 3, "45000"), 201)["id"])
    assert shipment["currencyCode"] == "KRW"
    assert dec(shipment["exchangeRate"]) == KRW_RATE
    invoice = get_sales_invoice(api, shipment["salesInvoiceId"])
    assert invoice["currencyCode"] == "KRW"
    assert dec(invoice["exchangeRate"]) == KRW_RATE
    assert dec(invoice["totDnAmt"]) == KRW_TOTAL
    assert dec(invoice["balAmt"]) == KRW_TOTAL
    assert _tot_base_amt(db, invoice["id"]) == KRW_BASE_TOTAL
    assert _move_prices(db, shipment["shipNo"]) == [Decimal("5.00")]

    # 2. KRW receipt at another rate: the invoice is closed and the exchange difference stored on the clearing
    receipt = expect(
        create_ar_receipt(
            api,
            k["id"],
            today,
            KRW_TOTAL,
            [(invoice["id"], KRW_TOTAL, 0)],
            currencyCode="KRW",
            exchangeRate=num(KRW_RECEIPT_RATE),
        ),
        201,
    )
    closed = get_sales_invoice(api, invoice["id"])
    assert dec(closed["balAmt"]) == 0
    assert closed["status"] == "CL"
    assert _fx_diff(db, receipt["id"]) == [KRW_FX_DIFF]

    # 3. USD invoice DK of K, in another currency than K's trade currency: the base currency at rate 1
    dk = expect(
        create_direct_invoice(
            api, k["id"], today, [(service_item["id"], 1, "100.00")], sd.no_tax_id, currencyCode="USD", exchangeRate=1
        ),
        201,
    )
    assert dk["currencyCode"] == "USD"
    assert dec(dk["exchangeRate"]) == 1
    assert _tot_base_amt(db, dk["id"]) == USD_TOTAL

    # 4. A KRW receipt of the same customer cannot clear the USD invoice: only the currency differs (SD-BR-721)
    r = create_ar_receipt(
        error_lang, k["id"], today, 100, [(dk["id"], 100, 0)], currencyCode="KRW", exchangeRate=num(KRW_RECEIPT_RATE)
    )
    expect_problem(r, 422, "SD-E-721")
    assert _value(db, "SELECT count(*) FROM sd_ar_receipt WHERE customer_id = %s", k["id"]) == 1
    assert _value(db, "SELECT bal_amt FROM sd_sales_invoice WHERE id = %s", dk["id"]) == USD_TOTAL

    # 5. A shipment of a KRW order line cannot be in USD
    so = expect(create_sales_order(api, k["id"], today, [(item["id"], 1, 45000)], sd.no_tax_id), 201)
    so_line = so["lines"][0]
    request = {
        "customerId": k["id"],
        "shipDt": today.isoformat(),
        "warehouseId": main,
        "currencyCode": "USD",
        "lines": [{"itemId": item["id"], "warehouseId": main, "shipQty": 1, "salesOrderLineId": so_line["id"]}],
    }
    shipments_before = _value(db, "SELECT count(*) FROM sd_shipment WHERE customer_id = %s", k["id"])
    invoices_before = _value(db, "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s", k["id"])
    expect_problem(error_lang.post(SHIPMENTS, json=request), 422, "SD-E-170")
    assert _value(db, "SELECT count(*) FROM sd_shipment WHERE customer_id = %s", k["id"]) == shipments_before
    assert _value(db, "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s", k["id"]) == invoices_before


# SD-TS-009 ----------------------------------------------------------------------------------------------------

USD_RATE = Decimal(1350)
USD_RECEIPT_RATE = Decimal(1380)
USD_PRICE = Decimal("100.50")
USD_INVOICE_TOTAL = Decimal("201.00")
USD_BASE_TOTAL = Decimal(271350)
USD_FX_DIFF = Decimal(6030)
KR_STOCK_COST = Decimal(50000)
# Unit price decimals by country and module (Seed values)
COUNTRY_DECIMALS = {("US", "MM"): 4, ("US", "SD"): 2, ("KR", "MM"): 2, ("KR", "SD"): 0}


@pytest.mark.scenario
@pytest.mark.country("KR")
@pytest.mark.ts("SD-TS-009")
@pytest.mark.br("BC-BR-412")
@pytest.mark.br("BC-BR-413")
@pytest.mark.br("BC-BR-414")
@pytest.mark.br("BC-BR-421")
@pytest.mark.br("BC-BR-423")
@pytest.mark.br("BC-BR-428")
@pytest.mark.br("BC-BR-429")
@pytest.mark.br("BC-BR-505")
@pytest.mark.br("SD-BR-131")
@pytest.mark.br("SD-BR-135")
@pytest.mark.br("SD-BR-722")
def test_usd_export_invoice_and_receipt_of_kr_company_with_exchange_difference(
    api, db, error_lang, sd, data_key, new_item, receive, service_item
):
    today, main = sd.today, sd.main_warehouse_id
    ensure_currency_in_use(api, "USD", "US", "US Dollar")
    ensure_exchange_rate(api, "USD", today, USD_RATE)
    zero_rated = tax_code_id(api, "VAT0")
    f = create_customer(api, f"{data_key}F", zero_rated, taxPartyType="INDIVIDUAL", currencyCode="USD")
    p = create_customer(api, f"{data_key}P", zero_rated, taxPartyType="INDIVIDUAL")
    item = new_item("I", "INVENTORY")
    receive((item["id"], 10, 50000))

    # 1. USD shipment with cents in the price; its invoice keeps the currency, rate and the customer's VAT0
    created = expect(_direct_shipment(api, f["id"], today, main, item["id"], 2, "100.50"), 201)
    shipment = get_shipment(api, created["id"])
    assert shipment["currencyCode"] == "USD"
    assert dec(shipment["exchangeRate"]) == USD_RATE
    invoice = get_sales_invoice(api, shipment["salesInvoiceId"])
    assert invoice["currencyCode"] == "USD"
    assert dec(invoice["exchangeRate"]) == USD_RATE
    assert [dec(line["dnPrc"]) for line in invoice["lines"]] == [USD_PRICE]
    assert [line["taxCodeId"] for line in invoice["lines"]] == [zero_rated]
    assert dec(invoice["supplyAmt"]) == USD_INVOICE_TOTAL
    assert dec(invoice["taxAmt"]) == 0
    assert dec(invoice["totDnAmt"]) == USD_INVOICE_TOTAL
    assert dec(invoice["balAmt"]) == USD_INVOICE_TOTAL
    assert _tot_base_amt(db, invoice["id"]) == USD_BASE_TOTAL
    assert _move_prices(db, shipment["shipNo"]) == [KR_STOCK_COST]  # won moving average cost, whatever the rate

    # 2. USD receipt at 1380: the invoice is closed and the exchange difference stored on the clearing
    receipt = expect(
        create_ar_receipt(
            api,
            f["id"],
            today,
            USD_INVOICE_TOTAL,
            [(invoice["id"], USD_INVOICE_TOTAL, 0)],
            currencyCode="USD",
            exchangeRate=num(USD_RECEIPT_RATE),
        ),
        201,
    )
    closed = get_sales_invoice(api, invoice["id"])
    assert dec(closed["balAmt"]) == 0
    assert closed["status"] == "CL"
    assert _fx_diff(db, receipt["id"]) == [USD_FX_DIFF]

    # 3. A KRW document takes the KR SD price decimals (0): refused, not rounded
    before = _value(db, "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s", p["id"])
    r = create_direct_invoice(error_lang, p["id"], today, [(service_item["id"], 1, "100.5")], zero_rated)
    expect_problem(r, 422, "BC-E-423")
    assert _value(db, "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s", p["id"]) == before

    # 4. Currency countries and unit price decimals by country
    localization = expect(api.get(LOCALIZATION), 200)
    countries = {c["currencyCode"]: c["countryCode"] for c in localization["currencies"]}
    assert countries["USD"] == "US"
    assert countries["KRW"] == "KR"
    decimals = {(d["countryCode"], d["module"]): d["unitPriceDecimals"] for d in localization["countryDecimals"]}
    assert {key: decimals.get(key) for key in COUNTRY_DECIMALS} == COUNTRY_DECIMALS
