"""BC-TS-006: code key lock and codes in use, exchange rate decimals and duplicates, an expired user, a menu not in use.

Serial: it turns the vendor master menu off and renames a shared SALES_REP code for a moment. The fixture `shared_state`
puts both back and deletes the test Major M with its Minor codes in its finally block, also when a step fails.
Errors are checked in ko and en (error_lang) by code. DB checks are SELECT only.
"""

from __future__ import annotations

import datetime as dt
from collections.abc import Iterator
from decimal import Decimal
from typing import Any

import psycopg
import pytest

from quro_tester.api import ApiClient, describe
from quro_tester.config import Settings
from quro_tester.data import (
    CODES,
    CUSTOMERS,
    EXCHANGE_RATES,
    body,
    company_today,
    create_customer,
    dec,
    ensure_currency_in_use,
    expect,
    expect_problem,
    tax_code_id,
    unique_key,
)
from quro_tester.users import MENUS, USERS, VENDOR_SCREEN, new_password

CODE_MAJORS = "/api/sys/code-majors"
VENDORS = "/api/mm/vendors"
ME = "/api/auth/me"
SALES_REP = "SALES_REP"
# Foreign currency F: not the company base currency (US company -> KRW, KR company -> USD)
FOREIGN = {"US": ("KRW", "KR", "Korean Won"), "KR": ("USD", "US", "US Dollar")}
# Text of a DB error or SQL that must not reach a response (AS IS defect)
DB_LEAK_MARKERS = (
    "violates",
    "constraint",
    "uq_sys_code",
    "fk_sys_code",
    "sys_code_m",
    "sqlstate",
    "npgsql",
    "select ",
)

MAJOR_SQL = """
SELECT count(*) FROM sys_code_major m JOIN bc_company c ON c.id = m.company_id
WHERE c.company_code = %s AND m.major_code = %s
"""
VENDOR_SQL = """
SELECT count(*) FROM bc_vendor v JOIN bc_company c ON c.id = v.company_id
WHERE c.company_code = %s AND v.v_name = %s
"""
MINOR_SQL = """
SELECT count(*) FROM sys_code_minor n
JOIN sys_code_major m ON m.id = n.major_id
JOIN bc_company c ON c.id = m.company_id
WHERE c.company_code = %s AND m.major_code = %s AND n.minor_code = %s
"""


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _assert_no_db_text(response) -> None:
    text = response.text.lower()
    leaked = [m for m in DB_LEAK_MARKERS if m in text]
    assert not leaked, f"The response shows DB error text: {leaked}"


def _major(api: ApiClient, code: str) -> dict[str, Any] | None:
    rows = expect(api.get(CODE_MAJORS, params={"majorCode": code}), 200)
    return next((r for r in rows if r["majorCode"] == code), None)


def _minors(api: ApiClient, major: str) -> list[dict[str, Any]]:
    return expect(api.get(CODES, params={"majorCode": major}), 200)


def _minor(api: ApiClient, major: str, code: str) -> dict[str, Any] | None:
    return next((r for r in _minors(api, major) if r["minorCode"] == code), None)


def _minor_update(row: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """An update row of a Minor code as read, then the given changes."""
    update = {
        "id": row["id"],
        "minorCode": row["minorCode"],
        "names": dict(row["names"]),
        "sortOrder": row["sortOrder"],
        "useYn": row["useYn"],
        "attr1": row["attr1"],
        "attr2": row["attr2"],
        "updatedAt": row["updatedAt"],
    }
    update.update(changes)
    return update


def _save_minors(api: ApiClient, major: str, inserted=(), updated=(), deleted=()):
    request = {"majorCode": major, "inserted": list(inserted), "updated": list(updated), "deleted": list(deleted)}
    return api.put(CODES, json=request)


def _save_majors(api: ApiClient, inserted=(), updated=(), deleted=()):
    return api.put(CODE_MAJORS, json={"inserted": list(inserted), "updated": list(updated), "deleted": list(deleted)})


def _menu(api: ApiClient, menu_id: int) -> dict[str, Any]:
    found = [m for m in expect(api.get(MENUS), 200) if m["id"] == menu_id]
    assert found, f"GET {MENUS}: menu {menu_id} is gone"
    return found[0]


def _set_menu_valid(api: ApiClient, menu: dict[str, Any], valid_flag: str):
    row = {
        "id": menu["id"],
        "name": menu["name"],
        "type": menu["type"],
        "programId": menu["programId"],
        "module": menu["module"],
        "parentMenuCode": menu["parentMenuCode"],
        "validFlag": valid_flag,
        "updatedAt": menu["updatedAt"],
    }
    return api.put(MENUS, json={"inserted": [], "updated": [row], "deleted": []})


def _rates(api: ApiClient, currency: str, start: dt.date, end: dt.date) -> list[dict[str, Any]]:
    params = {"from": start.isoformat(), "to": end.isoformat(), "currencyCode": currency}
    return expect(api.get(EXCHANGE_RATES, params=params), 200)


@pytest.fixture
def shared_state(
    api: ApiClient, error_lang: ApiClient, run_id: str, base_codes: dict[str, list[str]]
) -> Iterator[dict]:
    """Saves the vendor master menu VM and the SALES_REP code R1, and gives the test Major M.

    The finally block runs also when a step fails: VM in use as it was, R1 with its names N1, M and its Minors deleted.
    """
    menus = expect(api.get(MENUS), 200)
    vm = next((m for m in menus if m.get("programId") == VENDOR_SCREEN), None)
    assert vm is not None, f"GET {MENUS}: no vendor master menu {VENDOR_SCREEN}"
    r1_code = base_codes[SALES_REP][0]
    r1 = _minor(api, SALES_REP, r1_code)
    assert r1 is not None, f"{SALES_REP} {r1_code} is not in the test DB"
    # The test runs in ko and en one after the other: the language keeps M of each run apart
    major = f"ZT_{run_id}_{error_lang.lang}".upper()[:30]
    state = {"vm": vm, "r1": r1, "major": major}
    try:
        yield state
    finally:
        problems: list[str] = []
        current = _menu(api, vm["id"])
        if current["validFlag"] != vm["validFlag"]:
            r = _set_menu_valid(api, current, vm["validFlag"])
            if r.status_code != 200:
                problems.append(f"menu VM: {describe(r)}")
        current_r1 = _minor(api, SALES_REP, r1_code)
        if current_r1 is not None and current_r1["names"] != r1["names"]:
            r = _save_minors(api, SALES_REP, updated=[_minor_update(current_r1, names=dict(r1["names"]))])
            if r.status_code != 200:
                problems.append(f"{SALES_REP} {r1_code}: {describe(r)}")
        if _major(api, major) is not None:
            minors = _minors(api, major)
            if minors:
                deleted = [{"id": m["id"], "updatedAt": m["updatedAt"]} for m in minors]
                r = _save_minors(api, major, deleted=deleted)
                if r.status_code != 200:
                    problems.append(f"Minors of {major}: {describe(r)}")
            m = _major(api, major)
            r = _save_majors(api, deleted=[{"id": m["id"], "updatedAt": m["updatedAt"]}])
            if r.status_code != 200:
                problems.append(f"Major {major}: {describe(r)}")
        assert not problems, "Clean-up failed: " + "; ".join(problems)


@pytest.mark.api
@pytest.mark.serial
@pytest.mark.ts("BC-TS-006")
@pytest.mark.br("BC-BR-007")
@pytest.mark.br("BC-BR-206")
@pytest.mark.br("SD-BR-902")
@pytest.mark.br("SD-BR-903")
@pytest.mark.br("SD-BR-905")
@pytest.mark.br("SD-BR-906")
@pytest.mark.br("SD-BR-907")
@pytest.mark.br("SD-BR-911")
@pytest.mark.br("SD-BR-912")
@pytest.mark.br("SD-BR-914")
def test_code_rate_user_and_menu_rules_enforced(
    api, db, error_lang, shared_state, role_r, user_client, settings: Settings, run_id
):
    major, r1, vm = shared_state["major"], shared_state["r1"], shared_state["vm"]
    company = settings.company_code
    lang = error_lang.lang
    r1_code = r1["minorCode"]
    today = company_today(api)
    no_tax = tax_code_id(api)

    # Sample data: customer C with rep R1, foreign currency F in use
    customer = create_customer(api, f"{unique_key(run_id)}C", no_tax, rep=r1_code)
    currency, country, currency_name = FOREIGN[settings.country]
    ensure_currency_in_use(api, currency, country, currency_name)

    # 1. Major M
    expect(_save_majors(api, inserted=[{"majorCode": major, "names": {"en": "Test"}, "useYn": True}]), 200)
    m = _major(api, major)
    assert m is not None, f"Major {major} was not saved"

    # 2. Minor A1 under M
    a1 = {"minorCode": "A1", "names": {"en": "Alpha"}, "sortOrder": 1, "useYn": True, "attr1": None, "attr2": None}
    expect(_save_minors(api, major, inserted=[a1]), 200)

    # 3. The Major code value cannot change; no DB error text
    changed = {"id": m["id"], "majorCode": f"ZU_{major[3:]}", "names": dict(m["names"]), "useYn": True}
    changed["updatedAt"] = m["updatedAt"]
    r = _save_majors(error_lang, updated=[changed])
    expect_problem(r, 422, "SD-E-902")
    _assert_no_db_text(r)
    assert _count(db, MAJOR_SQL, company, major) == 1
    assert _count(db, MAJOR_SQL, company, changed["majorCode"]) == 0

    # 4. A Major with Minor codes cannot be deleted: a business error, not the DB error
    r = _save_majors(error_lang, deleted=[{"id": m["id"], "updatedAt": m["updatedAt"]}])
    expect_problem(r, 422, "SD-E-903")
    _assert_no_db_text(r)
    assert _count(db, MAJOR_SQL, company, major) == 1

    # 5. The Minor code value cannot change
    a1_row = _minor(api, major, "A1")
    assert a1_row is not None, f"Minor A1 of {major} was not saved"
    expect_problem(_save_minors(error_lang, major, updated=[_minor_update(a1_row, minorCode="A2")]), 422, "SD-E-912")
    assert _count(db, MINOR_SQL, company, major, "A1") == 1
    assert _count(db, MINOR_SQL, company, major, "A2") == 0

    # 6. R1 is renamed: the name is not the stored value
    renamed = f"Renamed {run_id}"
    names = dict(r1["names"], en=renamed)
    current_r1 = _minor(api, SALES_REP, r1_code)
    expect(_save_minors(api, SALES_REP, updated=[_minor_update(current_r1, names=names)]), 200)

    # 7. The customer keeps the code R1 and shows the new name
    read = expect(api.get(f"{CUSTOMERS}/{customer['id']}"), 200)
    assert read["rep"] == r1_code
    assert _minor(api, SALES_REP, r1_code)["names"]["en"] == renamed
    with db.cursor() as cur:
        cur.execute("SELECT rep FROM bc_customer WHERE id = %s", (customer["id"],))
        assert cur.fetchone()[0] == r1_code

    # 8. A code in use cannot be deleted (the message says to turn it off instead)
    current_r1 = _minor(api, SALES_REP, r1_code)
    r = _save_minors(error_lang, SALES_REP, deleted=[{"id": current_r1["id"], "updatedAt": current_r1["updatedAt"]}])
    expect_problem(r, 422, "SD-E-914")
    _assert_no_db_text(r)
    assert _count(db, MINOR_SQL, company, SALES_REP, r1_code) == 1

    # 9. Rates of D5 (with 10 decimals) and D6; rows an earlier run left on these days are removed first
    d5, d6 = today - dt.timedelta(days=5), today - dt.timedelta(days=6)
    params = {"from": d6.isoformat(), "to": d5.isoformat(), "currencyCode": currency}
    left = _rates(api, currency, d6, d5)
    if left:
        deleted = [{"id": row["id"], "updatedAt": row["updatedAt"]} for row in left]
        request = {"added": [], "updated": [], "deleted": deleted}
        expect(api.post(f"{EXCHANGE_RATES}/batch", params=params, json=request), 200)
    added = [
        {"id": None, "rateDt": d5.isoformat(), "currencyCode": currency, "rate": 1234.5678901234, "updatedAt": None},
        {"id": None, "rateDt": d6.isoformat(), "currencyCode": currency, "rate": 1, "updatedAt": None},
    ]
    r = api.post(f"{EXCHANGE_RATES}/batch", params=params, json={"added": added, "updated": [], "deleted": []})
    assert r.status_code == 200, describe(r)

    # 10. Both rows, the D5 rate with its decimals
    rows = {row["rateDt"]: row for row in _rates(api, currency, d6, d5)}
    assert set(rows) == {d5.isoformat(), d6.isoformat()}
    assert dec(rows[d5.isoformat()]["rate"]) == Decimal("1234.5678901234")

    # 11. Moving the D6 row to D5 repeats (D5, F)
    d6_row = rows[d6.isoformat()]
    moved = {
        "id": d6_row["id"],
        "rateDt": d5.isoformat(),
        "currencyCode": currency,
        "rate": 1,
        "updatedAt": d6_row["updatedAt"],
    }
    r = error_lang.post(f"{EXCHANGE_RATES}/batch", params=params, json={"added": [], "updated": [moved], "deleted": []})
    expect_problem(r, 422, "SD-E-906")
    after = {row["rateDt"]: row for row in _rates(api, currency, d6, d5)}
    assert d6.isoformat() in after
    assert after[d6.isoformat()]["id"] == d6_row["id"]
    assert dec(after[d6.isoformat()]["rate"]) == 1

    # 12. A user whose use period ended yesterday cannot sign in, even with the right password
    role_id, _ = role_r
    user_id = f"t{run_id}-u5-{lang}".lower()
    password = new_password()
    yesterday = today - dt.timedelta(days=1)
    user = {
        "userId": user_id,
        "password": password,
        "userName": user_id.upper(),
        "roleId": role_id,
        "userValidDt": yesterday.isoformat(),
    }
    expect(api.post(USERS, json=user), 201)
    client = user_client(lang)
    r = client.login(user_id, password)
    assert r.status_code == 403, describe(r)
    assert body(r)["code"] == "AUTH-004", describe(r)

    # 13. The vendor master menu is turned off
    expect(_set_menu_valid(api, _menu(api, vm["id"]), "N"), 200)

    # 14. The shared list GET has the login policy only, so it still reads; the change API of the menu is refused,
    # and my menus do not show it (docs/architecture/security.md)
    r = error_lang.get(VENDORS)
    assert r.status_code == 200, describe(r)
    vendor_name = f"{run_id} V14".upper()
    r = error_lang.post(VENDORS, json={"vName": vendor_name, "taxCodeId": no_tax})
    expect_problem(r, 403, "Common-E-007")
    assert _count(db, VENDOR_SQL, company, vendor_name) == 0
    me = expect(api.get(ME), 200)
    assert all(menu.get("programId") != VENDOR_SCREEN for menu in me["menus"]), f"{ME} still has {VENDOR_SCREEN}"

    # 15. The fixture `shared_state` puts VM and R1 back and deletes M in its finally block
