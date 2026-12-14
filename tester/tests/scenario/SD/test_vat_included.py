"""KR VAT included or excluded: the customer's flag and the company default, supply computed back from VAT included
prices, a change recalculating with the prices as they are, and the lock once a receipt cleared the invoice.

Scenario SD-TS-023 (tester/docs/scenarios/SD/). Runs only on a KR test DB and is serial: step 7 changes the company VAT
included default, and it is set back to false after the test. The tax calculation unit is the default DOCUMENT. Expected
amounts are the scenario document's values as constants; tax_included is checked with SELECT on the test DB.

Step 6 (a Credit Memo of original invoice 3 with another flag, 400 BC-E-553) has no API input: POST
/api/sd/credit-memos takes no original invoice, and only a Credit Memo a sales return made has one (BC-BR-553,
SD-BR-557). It is left out until the scenario document says how the original invoice is given.
"""

from __future__ import annotations

from collections.abc import Callable, Iterator
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    ITEMS,
    LOCALIZATION,
    SALES_INVOICES,
    SALES_ORDERS,
    create_ar_receipt,
    create_customer,
    dec,
    expect,
    expect_problem,
    get_sales_invoice,
    invoice_update_request,
    localization_setting,
    num,
    put_tax_calc_mode,
    put_tax_included_default,
    tax_code_ids,
)

# Sales price of I1, VAT excluded (scenario "사전 데이터" 4)
I1_PRICE = 10000
# Steps 1 and 7: 10000 x 1.1 (BC-BR-552)
INCLUDED_PRICE = Decimal(11000)
# Step 3: taxable 15501 at 10% computed back, allocated by amount over the taxable lines
STEP3_LINE_TAX = [Decimal(909), Decimal(500), Decimal(0)]
STEP3_LINE_SUPPLY = [Decimal(9092), Decimal(5000), Decimal(3000)]
STEP3_SUPPLY, STEP3_TAX, STEP3_TOTAL = Decimal(17092), Decimal(1409), Decimal(18501)
# Step 4: the same prices, VAT excluded
STEP4_SUPPLY, STEP4_TAX, STEP4_TOTAL = Decimal(18501), Decimal(1550), Decimal(20051)
RECEIPT_AMT = 1000


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        row = cur.fetchone()
    assert row is not None
    return row


def _rows(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _order_tax_included(db: psycopg.Connection, so_id: int) -> bool:
    return _one(db, "SELECT tax_included FROM sd_sales_order WHERE id = %s", so_id)["tax_included"]


def _invoice_tax_included(db: psycopg.Connection, invoice_id: int) -> bool:
    return _one(db, "SELECT tax_included FROM sd_sales_invoice WHERE id = %s", invoice_id)["tax_included"]


def _service_item(
    api: ApiClient, code: str, item_class: str, vat_kind: str, price: int | None = None
) -> dict[str, Any]:
    request: dict[str, Any] = {
        "itemCd": code,
        "itemName": f"{code} ITEM",
        "itemType": "SERVICE",
        "itemClass": item_class,
        "taxable": True,
        "vatKind": vat_kind,
    }
    if price is not None:
        # The standard sales price: the order's default when the customer's price level has no price (SD-BR-401)
        request["soUsdPrc"] = price
    return expect(api.post(ITEMS, json=request), 201)


def _order(api: ApiClient, customer_id: int, so_dt, item_id: int):
    """A sales order of one line, qty 1, without price or taxIncluded: both are defaults."""
    request = {
        "customerId": customer_id,
        "soDt": so_dt.isoformat(),
        "lines": [{"itemId": item_id, "soQty": 1}],
        "updatePriceLevel": False,
    }
    return api.post(SALES_ORDERS, json=request)


def _invoice(api: ApiClient, customer_id: int, dn_dt, lines: list[tuple[int, int]], **extra: Any):
    """A direct invoice of (item ID, price) lines, qty 1; tax code: the customer's or the exempt one (SD-BR-132)."""
    request: dict[str, Any] = {
        "customerId": customer_id,
        "dnDt": dn_dt.isoformat(),
        "lines": [{"itemId": item, "dnQty": 1, "dnPrc": num(prc)} for item, prc in lines],
        "updateCustomerShipTo": False,
    }
    request.update(extra)
    return api.post(SALES_INVOICES, json=request)


def _sorted_lines(document: dict[str, Any]) -> list[dict[str, Any]]:
    return sorted(document["lines"], key=lambda line: line["seq"])


@pytest.fixture
def tax_included_default(request: pytest.FixtureRequest, api: ApiClient) -> Iterator[Callable[[bool], None]]:
    """Starts with the company VAT included default false and sets it false again after the test (serial tests only)."""
    if request.node.get_closest_marker("serial") is None:
        pytest.fail("tax_included_default changes company-wide state: mark the test @pytest.mark.serial")

    def change(value: bool) -> None:
        saved = expect(put_tax_included_default(api, value), 200)
        assert saved["taxIncludedDefault"] is value

    if expect(api.get(LOCALIZATION), 200)["taxIncludedDefault"]:
        change(False)
    yield change
    expect(put_tax_included_default(api, False), 200)


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.country("KR")
@pytest.mark.ts("SD-TS-023")
@pytest.mark.br("BC-BR-543")
@pytest.mark.br("BC-BR-544")
@pytest.mark.br("BC-BR-545")
@pytest.mark.br("BC-BR-549")
@pytest.mark.br("BC-BR-550")
@pytest.mark.br("BC-BR-551")
@pytest.mark.br("BC-BR-552")
@pytest.mark.br("BC-BR-553")
def test_vat_included_defaults_computed_back_switched_and_locked_after_receipt(
    api, db, error_lang, sd, data_key, base_codes, tax_included_default
):
    today = sd.today
    item_class = base_codes["ITEM_CLASS"][0]
    if localization_setting(api)["taxCalcMode"] != "DOCUMENT":
        put_tax_calc_mode(api, "DOCUMENT")
    vat10 = tax_code_ids(api)["VAT10"]
    cust_b = create_customer(api, f"{data_key}B", vat10, taxIncluded=True)
    cust_n = create_customer(api, f"{data_key}N", vat10)
    assert cust_b["taxIncluded"] is True
    assert cust_n["taxIncluded"] is None
    i1 = _service_item(api, f"{data_key}I1", item_class, "TAXABLE", I1_PRICE)
    i2 = _service_item(api, f"{data_key}I2", item_class, "EXEMPT")

    # 1. Customer B's flag: the VAT excluded standard price gets the VAT
    so1 = expect(_order(api, cust_b["id"], today, i1["id"]), 201)
    assert so1["taxIncluded"] is True
    assert dec(so1["lines"][0]["soPrc"]) == INCLUDED_PRICE
    assert dec(so1["supplyAmt"]) == 10000
    assert dec(so1["taxAmt"]) == 1000
    assert dec(so1["totSoAmt"]) == INCLUDED_PRICE
    assert _order_tax_included(db, so1["id"]) is True

    # 2. Customer N has no flag: the company default false
    d2 = expect(_invoice(api, cust_n["id"], today, [(i1["id"], 10001)]), 201)
    assert d2["taxIncluded"] is False
    assert dec(d2["supplyAmt"]) == 10001
    assert dec(d2["taxAmt"]) == 1000
    assert dec(d2["totDnAmt"]) == 11001

    # 3. VAT included: tax computed back on the document, allocated over the taxable lines
    lines3 = [(i1["id"], 10001), (i1["id"], 5500), (i2["id"], 3000)]
    d3 = expect(_invoice(api, cust_n["id"], today, lines3, taxIncluded=True), 201)
    assert d3["taxIncluded"] is True
    lines = _sorted_lines(d3)
    assert [dec(line["taxAmt"]) for line in lines] == STEP3_LINE_TAX
    assert [dec(line["supplyAmt"]) for line in lines] == STEP3_LINE_SUPPLY
    assert dec(d3["supplyAmt"]) == STEP3_SUPPLY
    assert dec(d3["taxAmt"]) == STEP3_TAX
    assert dec(d3["totDnAmt"]) == STEP3_TOTAL
    assert dec(d3["balAmt"]) == STEP3_TOTAL
    stored = _rows(
        db,
        "SELECT dn_qty * dn_prc AS amt, supply_amt + tax_amt AS total FROM sd_sales_invoice_line"
        " WHERE sales_invoice_id = %s ORDER BY seq",
        d3["id"],
    )
    assert len(stored) == 3
    assert all(row["total"] == row["amt"] for row in stored), stored
    assert _invoice_tax_included(db, d3["id"]) is True

    # 4. VAT excluded: the prices stay, supply and tax are computed again
    request = invoice_update_request(get_sales_invoice(api, d3["id"]), taxIncluded=False)
    d4 = expect(api.put(f"{SALES_INVOICES}/{d3['id']}", json=request), 200)
    assert d4["taxIncluded"] is False
    assert [dec(line["dnPrc"]) for line in _sorted_lines(d4)] == [10001, 5500, 3000]
    assert dec(d4["supplyAmt"]) == STEP4_SUPPLY
    assert dec(d4["taxAmt"]) == STEP4_TAX
    assert dec(d4["totDnAmt"]) == STEP4_TOTAL
    assert dec(d4["balAmt"]) == STEP4_TOTAL
    assert _invoice_tax_included(db, d3["id"]) is False

    # 5. A receipt clears the invoice, which locks its flag
    expect(create_ar_receipt(api, cust_n["id"], today, RECEIPT_AMT, [(d3["id"], RECEIPT_AMT, 0)]), 201)
    request = invoice_update_request(get_sales_invoice(api, d3["id"]), taxIncluded=True)
    expect_problem(error_lang.put(f"{SALES_INVOICES}/{d3['id']}", json=request), 409, "BC-E-551")
    assert _invoice_tax_included(db, d3["id"]) is False

    # 6. Not run: no API input names the original invoice of a Credit Memo (module docstring)

    # 7. Company default true: customer N, who has no flag, takes it
    tax_included_default(True)
    so7 = expect(_order(api, cust_n["id"], today, i1["id"]), 201)
    assert so7["taxIncluded"] is True
    assert dec(so7["lines"][0]["soPrc"]) == INCLUDED_PRICE
    tax_included_default(False)
