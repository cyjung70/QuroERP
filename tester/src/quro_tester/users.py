"""Users, roles and menus for the auth scenarios (BC), made and changed through the admin API.

Passwords are made at run time and live only in memory. They never go into an assert message, a log or a report.
"""

from __future__ import annotations

import secrets
from typing import Any

import httpx

from quro_tester.api import describe

USERS = "/api/bc/users"
ROLES = "/api/sys/roles"
MENUS = "/api/sys/menus"
AUTH_SETTINGS = "/api/sys/auth-settings"

# Screens are found by program ID: menu codes come from the loaded menu data (BC-BR-216)
ITEM_SCREEN = "/bc/item"
VENDOR_SCREEN = "/mm/vendor"
CUSTOMER_SCREEN = "/sd/customer"
ROLE_MENU_SCREEN = "/bc/role-menu"


def new_password() -> str:
    """A password that meets the default rules: 16 characters, upper and lower case, digits and a symbol."""
    return f"Qt{secrets.token_hex(6)}#7"


def ok(r: httpx.Response, status: int = 200) -> Any:
    """The JSON body of a response with the expected status; the assert message has no body."""
    assert r.status_code == status, describe(r)
    return r.json() if r.content else None


def auth_settings(api: httpx.Client) -> dict[str, Any]:
    return ok(api.get(AUTH_SETTINGS))


def admin_user(api: httpx.Client, login_id: str) -> dict[str, Any]:
    """The user row of the signed-in admin (user ID is stored trimmed and in lower case, BC-BR-002)."""
    wanted = login_id.strip().lower()
    rows = ok(api.get(USERS, params={"userId": wanted, "size": 500}))["items"]
    found = [u for u in rows if u["userId"] == wanted]
    assert found, f"GET {USERS}: no row for the test admin"
    return found[0]


def create_user(api: httpx.Client, user_id: str, password: str, role_id: int) -> dict[str, Any]:
    """POST /api/bc/users. The user must change the password at the first sign-in (BC-BR-123)."""
    body = {"userId": user_id, "password": password, "userName": user_id.upper(), "roleId": role_id}
    return ok(api.post(USERS, json=body), 201)


def menu_ids(api: httpx.Client, *program_ids: str) -> dict[str, int]:
    """Menu id by program ID, for the screens asked for."""
    rows = ok(api.get(MENUS))
    found = {m["programId"]: m["id"] for m in rows if m.get("programId") in program_ids}
    missing = [p for p in program_ids if p not in found]
    assert not missing, f"GET {MENUS}: no menu for {', '.join(missing)}"
    return found


def role_menus(api: httpx.Client, role_id: int) -> list[dict[str, Any]]:
    return ok(api.get(f"{ROLES}/{role_id}/menus"))


def role_assignment(api: httpx.Client, role_id: int) -> dict[int, bool]:
    """The role's menus as menu id -> Full Access."""
    return {m["menuId"]: m["fullAccess"] for m in role_menus(api, role_id)}


def set_role_menus(api: httpx.Client, role_id: int, wanted: dict[int, bool]) -> httpx.Response:
    """Leaves the role with exactly the wanted menus (menu id → Full Access) in one save (PUT .../menus)."""
    current = {m["menuId"]: m for m in role_menus(api, role_id)}
    body = {
        "inserted": [{"menuId": i, "fullAccess": fa} for i, fa in wanted.items() if i not in current],
        "updated": [
            {"menuId": i, "fullAccess": fa, "updatedAt": current[i]["updatedAt"]}
            for i, fa in wanted.items()
            if i in current and current[i]["fullAccess"] != fa
        ],
        "deleted": [{"menuId": i, "updatedAt": m["updatedAt"]} for i, m in current.items() if i not in wanted],
    }
    if not (body["inserted"] or body["updated"] or body["deleted"]):
        return httpx.Response(200, request=httpx.Request("PUT", f"{ROLES}/{role_id}/menus"))
    return api.put(f"{ROLES}/{role_id}/menus", json=body)


def roles(api: httpx.Client) -> list[dict[str, Any]]:
    """Roles in use, in their sort order."""
    return ok(api.get(ROLES))


def role_with_screen(api: httpx.Client, program_id: str, admin_role_id: int) -> int:
    """A role with the screen assigned: another role first, the admin's own role only when no other has it."""
    ordered = [r["id"] for r in roles(api) if r["id"] != admin_role_id] + [admin_role_id]
    menu_id = menu_ids(api, program_id)[program_id]
    for role_id in ordered:
        if any(m["menuId"] == menu_id for m in role_menus(api, role_id)):
            return role_id
    raise AssertionError(f"No role has the {program_id} menu")
