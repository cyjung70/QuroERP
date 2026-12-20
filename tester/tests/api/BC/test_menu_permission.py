"""BC-TS-003: menu permissions on the API — no sign-in, menu not assigned, read only, Full Access — and my info scope.

The role R the test changes is saved first and put back as it was at the end (fixture `role_r` in tests/conftest.py).
"""

from __future__ import annotations

import pytest

from quro_tester.api import describe, problem_code
from quro_tester.users import (
    CUSTOMER_SCREEN,
    ITEM_SCREEN,
    ROLE_MENU_SCREEN,
    USERS,
    VENDOR_SCREEN,
    create_user,
    menu_ids,
    new_password,
    ok,
    role_assignment,
    role_menus,
    set_role_menus,
)

ITEMS = "/api/bc/items"
VENDORS = "/api/mm/vendors"
CUSTOMERS = "/api/sd/customers"
TAX_CODES = "/api/bc/tax-codes"
PROFILE = "/api/bc/user-profile"
ME = "/api/auth/me"

ROLE_MENU_SQL = """
SELECT rm.full_access FROM sys_role_menu rm
WHERE rm.role_id = %s AND rm.menu_id = %s
"""
ITEM_SQL = """
SELECT count(*) FROM bc_item i JOIN bc_company c ON c.id = i.company_id
WHERE c.company_code = %s AND i.item_cd = %s
"""
CUSTOMER_SQL = """
SELECT count(*) FROM bc_customer cu JOIN bc_company c ON c.id = cu.company_id
WHERE c.company_code = %s AND cu.c_name = %s
"""
USER_SQL = """
SELECT u.role_id, u.username, u.updated_at FROM sys_app_user u JOIN bc_company c ON c.id = u.company_id
WHERE c.company_code = %s AND u.userid = %s
"""


def _one(db, sql: str, *args):
    with db.cursor() as cur:
        cur.execute(sql, args)
        return cur.fetchone()


@pytest.mark.api
@pytest.mark.serial
@pytest.mark.ts("BC-TS-003")
@pytest.mark.br("BC-BR-101")
@pytest.mark.br("BC-BR-214")
@pytest.mark.br("BC-BR-215")
@pytest.mark.br("BC-BR-216")
def test_menu_permission_enforced_by_api_and_profile_keeps_role(
    api, error_lang, user_client, role_r, db, settings, run_id, base_codes
):
    lang = error_lang.lang
    role_id, admin_role = role_r
    menus = menu_ids(api, ITEM_SCREEN, VENDOR_SCREEN, CUSTOMER_SCREEN, ROLE_MENU_SCREEN)
    item_menu, vendor_menu = menus[ITEM_SCREEN], menus[VENDOR_SCREEN]

    # R keeps only the item master (read only) and the vendor master (Full Access)
    ok(set_role_menus(api, role_id, {item_menu: False, vendor_menu: True}))

    user_id = f"t{run_id}-u3-{lang}".lower()
    p0, p1 = new_password(), new_password()
    create_user(api, user_id, p0, role_id)
    client = user_client(lang)
    r = client.login(user_id, p0)
    assert r.status_code == 200, describe(r)
    r = client.change_password(p0, p1)
    assert r.status_code == 200, describe(r)
    r = client.login(user_id, p1)
    assert r.status_code == 200, describe(r)

    # 1: no token
    with error_lang.anonymous() as anonymous:
        r = anonymous.get(USERS)
    assert r.status_code == 401, describe(r)

    # 2: read only may read
    r = client.get(ITEMS)
    assert r.status_code == 200, describe(r)

    # 3: read only may not change, refused by the API (not only the screen)
    item_cd = f"{run_id}I3{lang}".upper()
    item = {"itemCd": item_cd, "itemName": f"{run_id} item {lang}", "itemClass": base_codes["ITEM_CLASS"][0]}
    r = client.post(ITEMS, json=item)
    assert (r.status_code, problem_code(r)) == (403, "Common-E-007"), describe(r)
    assert _one(db, ITEM_SQL, settings.company_code, item_cd)[0] == 0

    # 4: a menu not assigned. The shared list GET (lists, finders) has the login policy only, so it reads;
    # the change API of the screen is refused (docs/architecture/security.md)
    tax_codes = ok(api.get(TAX_CODES))
    none_code = [t["id"] for t in tax_codes if t["taxCode"] == "NONE"]
    assert none_code, f"GET {TAX_CODES}: no NONE tax code"
    r = client.get(CUSTOMERS)
    assert r.status_code == 200, describe(r)
    customer_name = f"{run_id} C4 {lang}".upper()
    customer = {"cName": customer_name, "taxCodeId": none_code[0]}
    r = client.post(CUSTOMERS, json=customer)
    assert (r.status_code, problem_code(r)) == (403, "Common-E-007"), describe(r)
    assert _one(db, CUSTOMER_SQL, settings.company_code, customer_name)[0] == 0

    # 5: Full Access may change
    vendor = {"vName": f"{run_id} V3 {lang}", "phone1": "555-0100", "zipCode": "10001", "taxCodeId": none_code[0]}
    if settings.country == "KR":
        vendor["taxPartyType"] = "INDIVIDUAL"
    else:
        # The US country pack makes the vendor state REQUIRED (BC-BR-432)
        vendor["state"] = "NY"
    r = client.post(VENDORS, json=vendor)
    assert r.status_code == 201, describe(r)

    # 6: the admin gives the item master Full Access
    current = {m["menuId"]: m for m in role_menus(api, role_id)}
    body = {
        "inserted": [],
        "updated": [{"menuId": item_menu, "fullAccess": True, "updatedAt": current[item_menu]["updatedAt"]}],
        "deleted": [],
    }
    r = api.put(f"/api/sys/roles/{role_id}/menus", json=body)
    assert r.status_code == 200, describe(r)
    assert _one(db, ROLE_MENU_SQL, role_id, item_menu)[0] == "Y"

    # 7: the change applies from the next request
    r = client.post(ITEMS, json=item)
    assert r.status_code == 201, describe(r)

    # 8: my info changes only the allowed values; a role or another user ID in the body is ignored (BC-BR-101)
    admin_before = _one(db, USER_SQL, settings.company_code, settings.user.strip().lower())
    profile = ok(client.get(PROFILE))
    new_name = f"{run_id} U3 {lang} renamed"
    update = {
        "userName": new_name,
        "email": profile["email"],
        "phone": profile["phone"],
        "langCode": profile["langCode"],
        "defaultWarehouseId": profile["defaultWarehouseId"],
        "updatedAt": profile["updatedAt"],
        "roleId": admin_role,
        "userId": settings.user.strip().lower(),
    }
    r = client.put(PROFILE, json=update)
    assert r.status_code == 200, describe(r)
    role_after, name_after, _ = _one(db, USER_SQL, settings.company_code, user_id)
    assert (role_after, name_after) == (role_id, new_name)
    assert _one(db, USER_SQL, settings.company_code, settings.user.strip().lower()) == admin_before

    # 9: my menus are R's assignment only
    r = client.get(ME)
    assert r.status_code == 200, describe(r)
    screens = {m["programId"] for m in r.json()["menus"] if m["fullAccess"] is not None}
    assert screens == {ITEM_SCREEN, VENDOR_SCREEN}

    # 10: the admin cannot take the role menu screen's Full Access from the own role (BC-BR-216)
    admin_menus = {m["menuId"]: m for m in role_menus(api, admin_role)}
    role_menu = menus[ROLE_MENU_SCREEN]
    assert admin_menus.get(role_menu, {}).get("fullAccess") is True, "the admin role has no Full Access to role menus"
    before = role_assignment(api, admin_role)
    body = {
        "inserted": [],
        "updated": [{"menuId": role_menu, "fullAccess": False, "updatedAt": admin_menus[role_menu]["updatedAt"]}],
        "deleted": [],
    }
    r = error_lang.put(f"/api/sys/roles/{admin_role}/menus", json=body)
    assert (r.status_code, problem_code(r)) == (422, "BC-E-216"), describe(r)
    assert role_assignment(api, admin_role) == before
