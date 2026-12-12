"""KR VAT: taxable, zero-rated and exempt lines on one invoice, tax allocated in whole won, the tax invoice PDF.

Scenario SD-TS-007 (tester/docs/scenarios/SD/). Runs only on a KR test DB and is serial: step 5 changes the company tax
calculation unit to LINE, and it is set back to DOCUMENT after the test. Expected tax and totals are the scenario
document's values as constants. The PDF steps check only status and Content-Type.
"""

from __future__ import annotations

from collections.abc import Callable, Iterator
from decimal import Decimal
from typing import Any

import psycopg
import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    ITEMS,
    SALES_INVOICES,
    create_customer,
    dec,
    ensure_business_place_details,
    expect,
    expect_problem,
    num,
    put_tax_calc_mode,
    tax_code_ids,
)

# Fake numbers: only the check digit is right
CUSTOMER_REG_NO = "1234567891"
COMPANY_REG_NO = "9999999997"

# Step 1 (DOCUMENT): VAT10 302 allocated over lines 1-3, the difference -1 goes to line 1
DOCUMENT_LINE_TAX = [Decimal(100), Decimal(101), Decimal(101), Decimal(0), Decimal(0)]
# Step 5 (LINE): each line rounded on its own
LINE_LINE_TAX = [Decimal(101), Decimal(101), Decimal(100), Decimal(0), Decimal(0)]
SUPPLY, TAX, TOTAL = Decimal(15015), Decimal(302), Decimal(15317)
LINE_CODES = ["VAT10", "VAT10", "VAT10", "VATEX", "VAT0"]
# Step 3: 1000 at 10%
P_TAX, P_TOTAL = Decimal(100), Decimal(1100)


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _service_item(api: ApiClient, code: str, item_class: str, vat_kind: str) -> dict[str, Any]:
    request = {
        "itemCd": code,
        "itemName": f"{code} ITEM",
        "itemType": "SERVICE",
        "itemClass": item_class,
        "taxable": True,
        "vatKind": vat_kind,
    }
    return expect(api.post(ITEMS, json=request), 201)


def _invoice(api: ApiClient, customer_id: int, dn_dt, lines: list[dict[str, Any]]):
    request = {"customerId": customer_id, "dnDt": dn_dt.isoformat(), "lines": lines, "updateCustomerShipTo": False}
    return api.post(SALES_INVOICES, json=request)


def _line(item_id: int, qty: int, prc: int | str, tax_id: int | None = None) -> dict[str, Any]:
    line: dict[str, Any] = {"itemId": item_id, "dnQty": qty, "dnPrc": num(prc)}
    if tax_id is not None:
        line["taxCodeId"] = tax_id
    return line


def _tax_invoice_pdf(api: ApiClient, invoice_id: int):
    return api.get(f"{SALES_INVOICES}/{invoice_id}/print/tax-invoice.pdf")


@pytest.fixture
def tax_calc_mode(request: pytest.FixtureRequest, api: ApiClient) -> Iterator[Callable[[str], None]]:
    """Changes the company tax calculation unit; DOCUMENT is set again after the test (serial tests only)."""
    if request.node.get_closest_marker("serial") is None:
        pytest.fail("tax_calc_mode changes company-wide state: mark the test @pytest.mark.serial")

    def change(mode: str) -> None:
        assert put_tax_calc_mode(api, mode)["taxCalcMode"] == mode

    yield change
    put_tax_calc_mode(api, "DOCUMENT")


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.country("KR")
@pytest.mark.ts("SD-TS-007")
@pytest.mark.br("BC-BR-421")
@pytest.mark.br("BC-BR-423")
@pytest.mark.br("BC-BR-505")
@pytest.mark.br("BC-BR-541")
@pytest.mark.br("BC-BR-542")
@pytest.mark.br("BC-BR-543")
@pytest.mark.br("SD-BR-132")
@pytest.mark.br("SD-BR-134")
def test_vat_mixed_invoice_allocated_in_whole_won_with_tax_invoice(
    api, db, error_lang, sd, data_key, base_codes, tax_calc_mode
):
    today = sd.today
    item_class = base_codes["ITEM_CLASS"][0]
    codes = tax_code_ids(api)
    code_of = {v: k for k, v in codes.items()}
    tax_calc_mode("DOCUMENT")
    ensure_business_place_details(api, COMPANY_REG_NO, "Tester")
    business = create_customer(
        api,
        f"{data_key}B",
        codes["VAT10"],
        taxPartyType="BUSINESS",
        businessRegNo=CUSTOMER_REG_NO,
        ceoName="CEO B",
        addr1="ADDRESS B",
        city="SEOUL",
        businessType="SERVICE",
        businessItem="SOFTWARE",
    )
    person = create_customer(api, f"{data_key}P", codes["VAT10"], taxPartyType="INDIVIDUAL")
    i1 = _service_item(api, f"{data_key}I1", item_class, "TAXABLE")
    i2 = _service_item(api, f"{data_key}I2", item_class, "EXEMPT")
    mixed_lines = [
        _line(i1["id"], 1, 1006),
        _line(i1["id"], 1, 1005),
        _line(i1["id"], 1, 1004),
        _line(i2["id"], 2, 5000),
        _line(i1["id"], 1, 2000, codes["VAT0"]),
    ]

    # 1. DOCUMENT: the exempt item gets VATEX though the customer's code is VAT10; 302 allocated in whole won
    d1 = expect(_invoice(api, business["id"], today, mixed_lines), 201)
    lines = sorted(d1["lines"], key=lambda line: line["seq"])
    assert [code_of[line["taxCodeId"]] for line in lines] == LINE_CODES
    assert [dec(line["taxAmt"]) for line in lines] == DOCUMENT_LINE_TAX
    assert dec(d1["supplyAmt"]) == SUPPLY
    assert dec(d1["taxAmt"]) == TAX
    assert dec(d1["totDnAmt"]) == TOTAL
    assert dec(d1["balAmt"]) == TOTAL

    # 2. Tax invoice of a business customer
    r = _tax_invoice_pdf(api, d1["id"])
    assert r.status_code == 200
    assert r.headers["content-type"].startswith("application/pdf")

    # 3. An individual customer
    d3 = expect(_invoice(api, person["id"], today, [_line(i1["id"], 1, 1000)]), 201)
    assert dec(d3["taxAmt"]) == P_TAX
    assert dec(d3["totDnAmt"]) == P_TOTAL

    # 4. No tax invoice for an individual
    expect_problem(_tax_invoice_pdf(error_lang, d3["id"]), 422, "SD-E-134")

    # 5. LINE: the same input, the same totals, each line rounded on its own
    tax_calc_mode("LINE")
    d5 = expect(_invoice(api, business["id"], today, mixed_lines), 201)
    lines = sorted(d5["lines"], key=lambda line: line["seq"])
    assert [dec(line["taxAmt"]) for line in lines] == LINE_LINE_TAX
    assert dec(d5["taxAmt"]) == TAX
    assert dec(d5["totDnAmt"]) == TOTAL
    tax_calc_mode("DOCUMENT")

    # 6. KRW unit prices have no decimals: refused, not rounded
    before = _count(db, "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s", business["id"])
    expect_problem(_invoice(error_lang, business["id"], today, [_line(i1["id"], 1, "1000.5")]), 422, "BC-E-423")
    assert _count(db, "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s", business["id"]) == before
