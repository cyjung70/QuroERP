"""BC-TS-009: another company's data is neither read nor changed, and business keys, document numbers and codes are each
company's own.

Company A is the test company (`api`), company B a company this test makes through the company API (`api_company`).
The normal flow (steps 1, 5, 7, 8, 10) runs once; the steps that expect errors (2-4, 6, 9) run in ko and en
(tester/AGENTS.md §5.4). Each test makes its own company B, so the tests run in parallel: the company code carries the
run ID and a tag of the test. Rows are checked with SELECT only.
"""

from __future__ import annotations

import datetime as dt
import uuid
from collections.abc import Iterator
from contextlib import contextmanager
from typing import Any

import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    CODES,
    ITEMS,
    PURCHASE_ORDERS,
    VENDORS,
    company_today,
    create_item,
    create_purchase_order,
    create_vendor,
    ensure_base_codes,
    expect,
    expect_problem,
    item_update_request,
    po_update_request,
    tax_code_id,
)

COMPANY = "/api/bc/company"
CODE_LIST = "/api/codes"
ITEM_TYPE = "ITEM_TYPE"
NOT_FOUND = "Common-E-006"
PO_ITEM_NOT_FOUND = "MM-E-014"
LOGIN_FAILED = "AUTH-002"
# Document number digits after PO + yymm (MM-BR-017, SD-BR-006)
PO_SEQ_DIGITS = 6

COMPANY_ID_SQL = "SELECT id FROM bc_company WHERE company_code = %s"
ITEM_ROWS_SQL = "SELECT company_id FROM bc_item WHERE item_cd = %s ORDER BY company_id"
ITEM_NAME_SQL = "SELECT item_name FROM bc_item WHERE id = %s"
VENDOR_CONTACT_SQL = "SELECT contact FROM bc_vendor WHERE id = %s"
PO_REMARKS_SQL = "SELECT remarks FROM mm_purchase_order WHERE id = %s"
COMPANY_PO_COUNT_SQL = "SELECT count(*) FROM mm_purchase_order WHERE company_id = %s"
PO_NUMBER_ROWS_SQL = """
SELECT company_id, count(*) FROM sys_document_number
WHERE trans_type = 'PO' AND company_id IN (%(a)s, %(b)s)
GROUP BY company_id
"""
ROW_COMPANY_SQL = {
    "bc_item": "SELECT company_id FROM bc_item WHERE id = %s",
    "bc_vendor": "SELECT company_id FROM bc_vendor WHERE id = %s",
    "mm_purchase_order": "SELECT company_id FROM mm_purchase_order WHERE id = %s",
}
PO_LINE_COMPANY_SQL = "SELECT DISTINCT company_id FROM mm_purchase_order_line WHERE purchase_order_id = %s"


def _rows(db, sql: str, args: Any) -> list[tuple]:
    with db.cursor() as cur:
        cur.execute(sql, args)
        return cur.fetchall()


def _one(db, sql: str, args: Any) -> Any:
    rows = _rows(db, sql, args)
    return rows[0][0] if rows else None


def _company_code(run_id: str, tag: str) -> str:
    """QB + the run ID's last 6 characters + a 2-character tag of the test: 10 characters, ^[A-Z0-9_-]+$."""
    return f"QB{run_id[-6:]}{tag}"


def _item_code(run_id: str) -> str:
    """ISO- + run ID + 4 random characters: unique across the tests of the run, 17 of the 18 item code characters."""
    return f"ISO-{run_id}{uuid.uuid4().hex[:4].upper()}"


def _company_a_data(api: ApiClient, run_id: str, item_class: str) -> tuple[dict, dict, dict]:
    """Prior data 3: a service item ISO-…, vendor V-A and a purchase order saved as DR, all in company A."""
    code = _item_code(run_id)
    item = create_item(api, code, item_class, "SERVICE")
    vendor = create_vendor(api, f"{code}A", tax_code_id(api))
    po = expect(create_purchase_order(api, vendor["id"], company_today(api), [(item["id"], 1, 10)]), 201)
    assert po["status"] == "DR"
    return item, vendor, po


def _code_names(client: ApiClient, major: str) -> dict[str, str]:
    """Code -> name of the Major's codes in the client's company and language (GET /api/codes/{major})."""
    rows = expect(client.get(f"{CODE_LIST}/{major}", params={"lang": client.lang}), 200)
    return {row["code"]: row["name"] for row in rows}


@contextmanager
def _renamed_code(api: ApiClient, major: str, tag: str) -> Iterator[str]:
    """Prior data 3: company A's first Minor of the Major gets names with the tag; the names are put back at the end."""
    rows = expect(api.get(CODES, params={"majorCode": major}), 200)
    row = rows[0]
    original = dict(row["names"])

    def save(names: dict[str, str], updated_at: str) -> None:
        update = {
            "id": row["id"],
            "minorCode": row["minorCode"],
            "names": names,
            "sortOrder": row["sortOrder"],
            "useYn": row["useYn"],
            "attr1": row["attr1"],
            "attr2": row["attr2"],
            "updatedAt": updated_at,
        }
        expect(api.put(CODES, json={"majorCode": major, "inserted": [], "updated": [update], "deleted": []}), 200)

    save({lang: f"{name} {tag}" for lang, name in original.items()}, row["updatedAt"])
    try:
        yield row["minorCode"]
    finally:
        current = [r for r in expect(api.get(CODES, params={"majorCode": major}), 200) if r["id"] == row["id"]]
        save(original, current[0]["updatedAt"])


@pytest.mark.scenario
@pytest.mark.ts("BC-TS-009")
@pytest.mark.br("BC-BR-301")
@pytest.mark.br("BC-BR-121")
@pytest.mark.br("SD-BR-006")
def test_company_isolation_keys_numbers_codes_are_per_company(api, api_company, db, settings, run_id, base_codes):
    # Prior data 2: company B with the test company's country, signed in as its first admin
    b = api_company(_company_code(run_id, "NF"))
    company_a = _one(db, COMPANY_ID_SQL, (settings.company_code,))
    assert company_a is not None
    assert company_a != b.company_id

    # Prior data 3: company A's item, vendor and DR purchase order; a code renamed after company B was made
    item_a, _, po_a = _company_a_data(api, run_id, base_codes["ITEM_CLASS"][0])
    default_names = _code_names(api, ITEM_TYPE)

    with _renamed_code(api, ITEM_TYPE, run_id) as renamed:
        assert _code_names(api, ITEM_TYPE)[renamed] != default_names[renamed]

        # Prior data 4: company B's business data codes (not copied) and vendor V-B
        codes_b = ensure_base_codes(b)
        vendor_b = create_vendor(b, f"{item_a['itemCd']}B", tax_code_id(b))

        # 1: company A's item is not found in company B
        found = expect(b.get(ITEMS, params={"itemCd": item_a["itemCd"]}), 200)
        assert found["items"] == []

        # 5: the same item code is made in company B: business keys are unique within a company
        item_b = create_item(b, item_a["itemCd"], codes_b["ITEM_CLASS"][0], "SERVICE")
        assert item_b["id"] != item_a["id"]
        owners = [row[0] for row in _rows(db, ITEM_ROWS_SQL, (item_a["itemCd"],))]
        assert sorted(owners) == sorted([company_a, b.company_id])

        # 7: company B numbers its purchase orders from 1 in the month of company A's order (SD-BR-006)
        po_dt = dt.date.fromisoformat(po_a["poDt"])
        po_b = expect(create_purchase_order(b, vendor_b["id"], po_dt, [(item_b["id"], 1, 10)]), 201)
        assert po_b["poNo"] == po_a["poNo"][:-PO_SEQ_DIGITS] + "1".zfill(PO_SEQ_DIGITS)
        number_rows = dict(_rows(db, PO_NUMBER_ROWS_SQL, {"a": company_a, "b": b.company_id}))
        assert number_rows.get(b.company_id) == 1, "company B has its own PO numbering row"
        assert number_rows.get(company_a, 0) >= 1

        # 8: company B's code keeps the default name, not the name changed in company A
        assert _code_names(b, ITEM_TYPE)[renamed] == default_names[renamed]

    # 10: each company reads its own company code and name (BC-BR-301)
    own_a = expect(api.get(COMPANY), 200)
    own_b = expect(b.get(COMPANY), 200)
    assert own_a["companyCode"] == settings.company_code
    assert own_b["companyCode"] == b.company_code
    assert own_b["name"] == f"{b.company_code} COMPANY"
    assert own_a["name"] != own_b["name"]

    # End: every row company B made has company B's id
    for table, row_id in (("bc_item", item_b["id"]), ("bc_vendor", vendor_b["id"]), ("mm_purchase_order", po_b["id"])):
        assert _one(db, ROW_COMPANY_SQL[table], (row_id,)) == b.company_id, f"{table} row of company B"
    assert [row[0] for row in _rows(db, PO_LINE_COMPANY_SQL, (po_b["id"],))] == [b.company_id]


@pytest.mark.scenario
@pytest.mark.ts("BC-TS-009")
@pytest.mark.br("BC-BR-017")
@pytest.mark.br("BC-BR-121")
def test_company_isolation_other_company_rows_not_found_login_refused(
    api, error_lang, api_company, db, settings, run_id, base_codes
):
    lang = error_lang.lang
    b = api_company(_company_code(run_id, lang.upper()), lang)
    item_a, vendor_a, po_a = _company_a_data(api, run_id, base_codes["ITEM_CLASS"][0])
    # Prior data 4: company B's business data codes, so the update below passes the code check of company B
    codes_b = ensure_base_codes(b)
    vendor_b = create_vendor(b, f"{item_a['itemCd']}B", tax_code_id(b))

    # 2: another company's id is the same as an id that does not exist (404, not 403)
    expect_problem(b.get(f"{ITEMS}/{item_a['id']}"), 404, NOT_FOUND)

    # 3: company B cannot change company A's item
    changed = item_update_request(item_a, itemName=f"{item_a['itemCd']} CHANGED", itemClass=codes_b["ITEM_CLASS"][0])
    expect_problem(b.put(f"{ITEMS}/{item_a['id']}", json=changed), 404, NOT_FOUND)
    assert _one(db, ITEM_NAME_SQL, (item_a["id"],)) == item_a["itemName"]

    # 4: company B cannot delete company A's item
    expect_problem(b.delete(f"{ITEMS}/{item_a['id']}", params={"updatedAt": item_a["updatedAt"]}), 404, NOT_FOUND)
    assert _one(db, ITEM_NAME_SQL, (item_a["id"],)) == item_a["itemName"]

    # 2-4 for the vendor and the purchase order of company A
    expect_problem(b.get(f"{VENDORS}/{vendor_a['id']}"), 404, NOT_FOUND)
    vendor_change = {"contact": f"{item_a['itemCd']} CHANGED", "updatedAt": vendor_a["updatedAt"]}
    expect_problem(b.put(f"{VENDORS}/{vendor_a['id']}", json=vendor_change), 404, NOT_FOUND)
    expect_problem(b.delete(f"{VENDORS}/{vendor_a['id']}", params={"updatedAt": vendor_a["updatedAt"]}), 404, NOT_FOUND)
    assert _one(db, VENDOR_CONTACT_SQL, (vendor_a["id"],)) == vendor_a["contact"]

    expect_problem(b.get(f"{PURCHASE_ORDERS}/{po_a['id']}"), 404, NOT_FOUND)
    po_change = po_update_request(po_a, remarks=f"{item_a['itemCd']} CHANGED")
    expect_problem(b.put(f"{PURCHASE_ORDERS}/{po_a['id']}", json=po_change), 404, NOT_FOUND)
    expect_problem(b.delete(f"{PURCHASE_ORDERS}/{po_a['id']}", params={"updatedAt": po_a["updatedAt"]}), 404, NOT_FOUND)
    assert _one(db, PO_REMARKS_SQL, (po_a["id"],)) == po_a["remarks"]
    assert expect(api.get(f"{PURCHASE_ORDERS}/{po_a['id']}"), 200)["status"] == "DR"

    # 6: a line with company A's item is refused like an item that does not exist (args: line 1)
    r = create_purchase_order(b, vendor_b["id"], company_today(b), [(item_a["id"], 1, 10)])
    problem = expect_problem(r, 422, PO_ITEM_NOT_FOUND)
    assert [str(a) for a in problem.get("args", [])] == ["1"]
    assert _one(db, COMPANY_PO_COUNT_SQL, (b.company_id,)) == 0

    # 9: company A's user cannot sign in to company B (BC-BR-017)
    with b.signed_out() as other:
        expect_problem(other.login(settings.user, settings.password), 401, LOGIN_FAILED)
