"""SD-TS-013: sales and purchase price tables save and delete, the credit limit warning, and the cart add check.

Not serial: it changes no company-wide setting (the cart lines are the admin's own, in one cart number). No country
marker: tax code NONE and whole prices. Errors and warnings are checked in ko and en (error_lang) by code and args. DB
checks are SELECT only.
"""

from __future__ import annotations

import uuid
from typing import Any

import psycopg
import pytest

from quro_tester.api import ApiClient
from quro_tester.config import Settings
from quro_tester.data import (
    CUSTOMERS,
    SALES_INVOICES,
    code_in_use,
    company_today,
    create_customer,
    create_item,
    dec,
    direct_invoice_line,
    expect,
    expect_problem,
    tax_code_id,
    unique_key,
)
from quro_tester.users import admin_user

SALES_PRICES = "/api/bc/sales-prices"
PURCHASE_PRICES = "/api/bc/purchase-prices"
CARTS = "/api/bc/carts"
CART_NO_MAJOR = "CART_NO"

# Text that would show a stored SQL statement, a DB error or the request body echoed in a response (AS IS defect)
LEAK_MARKERS = (
    "insert into",
    "update bc_",
    "delete from",
    "bc_sales_price",
    "bc_purchase_price",
    '"added"',
    '"salesprc"',
)


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _batch(added: list[dict[str, Any]] | None = None, deleted: list[dict[str, Any]] | None = None) -> dict[str, Any]:
    return {"added": added or [], "updated": [], "deleted": deleted or []}


def _sales_row(item_cd: str, price: int) -> dict[str, Any]:
    return {"id": None, "itemCd": item_cd, "salesPrc": price, "updatedAt": None}


def _purchase_row(item_cd: str, price: int) -> dict[str, Any]:
    return {"id": None, "itemCd": item_cd, "purchasePrc": price, "updatedAt": None}


def _key_of(rows: list[dict[str, Any]], item_cd: str) -> dict[str, Any]:
    found = [{"id": r["id"], "updatedAt": r["updatedAt"]} for r in rows if r["itemCd"] == item_cd]
    assert found, f"No saved price row for {item_cd}"
    return found[0]


def _assert_no_leak(response) -> None:
    text = response.text.lower()
    leaked = [m for m in LEAK_MARKERS if m in text]
    assert not leaked, f"The response shows SQL or the request body: {leaked}"


def _invoice(customer_id: int, today, sv_id: int, price: int, tax_id: int, **extra: Any) -> dict[str, Any]:
    request: dict[str, Any] = {
        "customerId": customer_id,
        "dnDt": today.isoformat(),
        "lines": [direct_invoice_line(sv_id, 1, price, tax_id)],
    }
    request.update(extra)
    return request


@pytest.fixture
def masters(api: ApiClient, run_id: str, error_lang: ApiClient, base_codes: dict[str, list[str]]) -> dict[str, Any]:
    """Items A1, A2 (codes with letters and '-'), service SV (standard price 80), customer C (level L, limit 100).

    L and Q are `L`/`Q` + the last 4 characters of run_id; the language is added because the test runs in ko and en,
    maybe at the same time on two xdist workers.
    """
    suffix = run_id[-4:].upper() + error_lang.lang.upper()
    rand = uuid.uuid4().hex[:4].upper()
    item_class = base_codes["ITEM_CLASS"][0]
    no_tax = tax_code_id(api)
    a1 = create_item(api, f"PX-{run_id}{rand}A", item_class, "INVENTORY")
    a2 = create_item(api, f"PX-{run_id}{rand}B", item_class, "INVENTORY")
    sv = create_item(api, f"{unique_key(run_id)}S", item_class, "SERVICE", soUsdPrc=80)
    level = f"L{suffix}"
    customer = create_customer(api, f"{unique_key(run_id)}C", no_tax, priceLevel=level, creditLimit=100)
    return {
        "level": level,
        "group": f"Q{suffix}",
        "a1": a1,
        "a2": a2,
        "sv": sv,
        "customer": customer,
        "no_tax": no_tax,
        "today": company_today(api),
    }


@pytest.mark.api
@pytest.mark.ts("SD-TS-013")
@pytest.mark.br("SD-BR-403")
@pytest.mark.br("SD-BR-407")
@pytest.mark.br("SD-BR-408")
@pytest.mark.br("SD-BR-409")
@pytest.mark.br("MM-BR-901")
@pytest.mark.br("MM-BR-903")
@pytest.mark.br("MM-BR-904")
def test_price_tables_delete_letter_item_codes_and_reject_bad_rows_whole(api, db, error_lang, masters):
    level, group = masters["level"], masters["group"]
    a1, a2, sv = masters["a1"], masters["a2"], masters["sv"]
    a1_cd = a1["itemCd"]
    price_sql = "SELECT count(*) FROM bc_sales_price WHERE price_level = %s AND item_id IN (%s, %s)"
    purchase_sql = "SELECT count(*) FROM bc_purchase_price WHERE vendor_price = %s AND item_id = %s"
    sales_batch = f"{SALES_PRICES}/batch"
    purchase_batch = f"{PURCHASE_PRICES}/batch"

    # 1. Add (L, A1, 12)
    rows = expect(api.post(sales_batch, params={"priceLevel": level}, json=_batch([_sales_row(a1_cd, 12)])), 200)

    # 2. Delete (L, A1): an item code with letters and '-' is deleted too
    key = _key_of(rows, a1_cd)
    expect(api.post(sales_batch, params={"priceLevel": level}, json=_batch(deleted=[key])), 200)

    # 3. Nothing is left in L
    assert expect(api.get(SALES_PRICES, params={"priceLevel": level}), 200) == []

    # 4. A price 0 on A2 refuses the whole save, A1 included; no SQL or request text in the response
    r = error_lang.post(
        sales_batch, params={"priceLevel": level}, json=_batch([_sales_row(a1_cd, 10), _sales_row(a2["itemCd"], 0)])
    )
    problem = expect_problem(r, 422, "SD-E-407")
    assert a2["itemCd"] in [str(a) for a in problem.get("args") or []]
    _assert_no_leak(r)
    assert _count(db, price_sql, level, a1["id"], a2["id"]) == 0

    # 5. A service item cannot have a sales price
    r = error_lang.post(sales_batch, params={"priceLevel": level}, json=_batch([_sales_row(sv["itemCd"], 10)]))
    expect_problem(r, 422, "SD-E-408")

    # 6. Purchase price: add (Q, A1, 5), then delete it
    rows = expect(api.post(purchase_batch, params={"vendorPrice": group}, json=_batch([_purchase_row(a1_cd, 5)])), 200)
    key = _key_of(rows, a1_cd)
    expect(api.post(purchase_batch, params={"vendorPrice": group}, json=_batch(deleted=[key])), 200)
    assert _count(db, purchase_sql, group, a1["id"]) == 0

    # 7. A purchase price below 0 is refused
    r = error_lang.post(purchase_batch, params={"vendorPrice": group}, json=_batch([_purchase_row(a1_cd, -1)]))
    expect_problem(r, 422, "MM-E-903")
    assert _count(db, purchase_sql, group, a1["id"]) == 0


@pytest.mark.api
@pytest.mark.ts("SD-TS-013")
@pytest.mark.br("SD-BR-308")
@pytest.mark.br("SD-BR-309")
def test_invoice_over_credit_limit_asks_then_saves_on_confirm(api, db, error_lang, masters):
    customer, sv, today, no_tax = masters["customer"], masters["sv"], masters["today"], masters["no_tax"]
    invoice_sql = "SELECT count(*) FROM sd_sales_invoice WHERE customer_id = %s"

    # 8. 80 stays within the limit of 100
    expect(api.post(SALES_INVOICES, json=_invoice(customer["id"], today, sv["id"], 80, no_tax)), 201)
    assert dec(expect(api.get(f"{CUSTOMERS}/{customer['id']}"), 200)["balAmt"]) == 80

    # 9. 50 more would be 130: the warning asks, nothing is saved
    r = error_lang.post(SALES_INVOICES, json=_invoice(customer["id"], today, sv["id"], 50, no_tax))
    problem = expect_problem(r, 422, "SD-W-309")
    assert problem.get("confirmField") == "confirmCreditLimit"
    # The body sends (credit limit, balance after this save) for its message (resource SD-W-309)
    assert [dec(a) for a in problem["args"]] == [100, 130]
    assert _count(db, invoice_sql, customer["id"]) == 1

    # 10. Confirmed, the invoice is saved and the balance is 130
    request = _invoice(customer["id"], today, sv["id"], 50, no_tax, confirmCreditLimit=True)
    expect(api.post(SALES_INVOICES, json=request), 201)
    assert dec(expect(api.get(f"{CUSTOMERS}/{customer['id']}"), 200)["balAmt"]) == 130
    assert _count(db, invoice_sql, customer["id"]) == 2


@pytest.mark.api
@pytest.mark.ts("SD-TS-013")
@pytest.mark.br("SD-BR-602")
def test_cart_add_zero_qty_or_unknown_group_rejected(api, db, error_lang, masters, run_id, settings: Settings):
    cart_no = int(code_in_use(api, CART_NO_MAJOR))
    user_id = admin_user(api, settings.user)["id"]
    cart_sql = "SELECT count(*) FROM bc_cart_item WHERE app_user_id = %s AND cart_no = %s"
    items = f"{CARTS}/{cart_no}/items"
    before = _count(db, cart_sql, user_id, cart_no)

    # 11. Quantity 0 is refused, not ignored
    r = error_lang.post(items, json={"itemGroupCd": masters["a1"]["itemCd"], "qty": 0})
    expect_problem(r, 422, "SD-E-602")
    assert _count(db, cart_sql, user_id, cart_no) == before

    # 12. An item group with no item is refused
    r = error_lang.post(items, json={"itemGroupCd": f"NOGROUP{run_id}", "qty": 1})
    expect_problem(r, 422, "SD-E-602")
    assert _count(db, cart_sql, user_id, cart_no) == before
