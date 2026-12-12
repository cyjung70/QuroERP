"""SD-TS-016: printed SD documents carry the saved numbers — the invoice number in full, every line (with or without a
grade) and the saved totals; the set component list has component quantities and no prices or amounts.

Not serial: no company-wide setting changes. No country marker: tax code NONE, and amounts are written with the decimals
of the company's base currency (QURO_COUNTRY: USD 2, KRW 0). Layout, fonts and logos are not checked (UAT checklist).
Item codes, document numbers and names hold random hex digits, so they are replaced by labels before numbers are found.
"""

from __future__ import annotations

import re
from decimal import Decimal
from typing import Any

import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    ITEMS,
    SALES_INVOICES,
    SALES_ORDERS,
    company_today,
    create_customer,
    create_direct_invoice,
    create_sales_order,
    describe,
    expect,
    get_sales_invoice,
    save_set_components,
    tax_code_id,
    unique_key,
)
from quro_tester.pdf import first_number_after, has_number, has_token, normalize, number_tokens, pdf_text

COMPANY = "/api/bc/company"
# Decimals of the base currency of the company country (BC-BR-311): USD 2, KRW 0
AMOUNT_DECIMALS = {"US": 2, "KR": 0}
INVOICE_NO = re.compile(r"DN\d{7}")


def _item(api: ApiClient, code: str, item_type: str, item_class: str, **fields: Any) -> dict[str, Any]:
    request: dict[str, Any] = {
        "itemCd": code,
        "itemName": f"{code} ITEM",
        "itemType": item_type,
        "itemClass": item_class,
        "taxable": True,
    }
    request.update(fields)
    return expect(api.post(ITEMS, json=request), 201)


def _pdf(api: ApiClient, path: str) -> str:
    r = api.get(path)
    assert r.status_code == 200, describe(r)
    assert r.headers.get("content-type", "").startswith("application/pdf"), describe(r)
    return pdf_text(r.content)


def _labelled(text: str, labels: dict[str, str]) -> str:
    """The text with each code or name (longest first) replaced by a label without digits."""
    for value in sorted(labels, key=len, reverse=True):
        text = text.replace(value, labels[value])
    return text


@pytest.fixture
def documents(api: ApiClient, run_id: str, base_codes: dict[str, list[str]], settings) -> dict[str, Any]:
    """Customer C, service items SA (grade G) and SB (no grade), stock items I and J, set S = I x 2 + J x 1,
    direct invoice D (SA 3 x 37, SB 1 x 59) and sales order O (S 2 x 100) (SD-TS-016 "사전 데이터")."""
    key = unique_key(run_id)
    item_class = base_codes["ITEM_CLASS"][0]
    grade = base_codes["GRADE"][0]
    today = company_today(api)
    no_tax = tax_code_id(api)
    codes = {name: f"PR{key}{name[-1]}" for name in ("SA", "SB", "I", "J", "S")}

    customer = create_customer(api, f"{key}C", no_tax)
    sa = _item(api, codes["SA"], "SERVICE", item_class, itemGrade=grade)
    sb = _item(api, codes["SB"], "SERVICE", item_class)
    _item(api, codes["I"], "INVENTORY", item_class, soUsdPrc=4321)
    _item(api, codes["J"], "INVENTORY", item_class, soUsdPrc=8765)
    s = _item(api, codes["S"], "SET", item_class)
    save_set_components(api, codes["S"], [(codes["I"], 2), (codes["J"], 1)])

    d = expect(create_direct_invoice(api, customer["id"], today, [(sa["id"], 3, 37), (sb["id"], 1, 59)], no_tax), 201)
    o = expect(create_sales_order(api, customer["id"], today, [(s["id"], 2, 100)], no_tax), 201)

    labels = {code: f"@{name}@" for name, code in codes.items()}
    labels[f"{key}C CUSTOMER"] = "@CUSTOMER@"
    labels[key] = "@KEY@"
    return {
        "codes": codes,
        "labels": labels,
        "decimals": AMOUNT_DECIMALS[settings.country],
        "invoice": d,
        "order": o,
    }


def _amount(value: int, decimals: int) -> str:
    return f"{Decimal(value):.{decimals}f}"


@pytest.mark.api
@pytest.mark.ts("SD-TS-016")
@pytest.mark.br("BC-BR-311")
@pytest.mark.br("SD-BR-106")
@pytest.mark.br("SD-BR-109")
@pytest.mark.br("SD-BR-112")
@pytest.mark.br("SD-BR-116")
def test_printed_documents_show_saved_numbers_and_set_components(api, documents):
    codes, labels, decimals = documents["codes"], documents["labels"], documents["decimals"]

    # 1. The saved invoice: number N (DN + 7 digits) and total T = 170
    d = get_sales_invoice(api, documents["invoice"]["id"])
    number = d["dnNo"]
    assert INVOICE_NO.fullmatch(number), f"invoice number {number} is not DN + 7 digits"
    assert d["totDnAmt"] == 170

    # 2. The invoice PDF: the full number, company name, both lines (also the one without a grade), line amounts, total
    company_name = normalize(expect(api.get(COMPANY), 200)["name"])
    text = _pdf(api, f"{SALES_INVOICES}/{d['id']}/print/sales-invoice.pdf")
    assert number in text, f"invoice number {number} is not printed in full"
    assert company_name in text, "company name is not printed"
    assert codes["SA"] in text, "line of SA (with a grade) is not printed"
    assert codes["SB"] in text, "line of SB (no grade) is not printed"
    numbers = _labelled(text, {**labels, number: "@DN@"})
    for value in (111, 59, 170):
        assert has_token(numbers, _amount(value, decimals)), f"amount {_amount(value, decimals)} is not printed"

    # 3. A document name not in the list
    r = api.get(f"{SALES_INVOICES}/{d['id']}/print/half-invoice.pdf")
    assert r.status_code == 404, describe(r)

    # 4. The set component list: I 2 x 2 = 4, J 2 x 1 = 2; no standard price or its amount, no order price or amount
    o = documents["order"]
    order_labels = {**labels, o["soNo"]: "@SO@"}
    text = _labelled(_pdf(api, f"{SALES_ORDERS}/{o['id']}/print/set-component-list.pdf"), order_labels)
    assert first_number_after(text, "@I@ ITEM") == 4, "component I qty 4 (2 x 2) is not printed"
    assert first_number_after(text, "@J@ ITEM") == 2, "component J qty 2 (2 x 1) is not printed"
    # The lines start at the set code: the header above may hold an address with any number
    assert "@S@" in text, "set item S is not printed"
    lines = text[text.find("@S@") :]
    for value in (4321, 8765, 17284, 17530, 100, 200):
        assert not has_number(lines, value), f"{value} (a price or amount) is printed on the set component list"

    # 5. The sales order PDF: S line price 100, amount 200, total 200
    text = _labelled(_pdf(api, f"{SALES_ORDERS}/{o['id']}/print/sales-order.pdf"), order_labels)
    assert "@S@" in text, "line of S is not printed"
    assert has_number(text, 100), "price 100 is not printed"
    # The line amount and the total are both 200
    assert number_tokens(text).count(_amount(200, decimals)) >= 2, (
        f"amount and total {_amount(200, decimals)} not printed"
    )
