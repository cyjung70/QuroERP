"""BC-TS-012: anyone writes notices and comments, only the author changes or deletes, other companies' notices hide.

U1 and U2 are users this test makes with a role that has no Full Access on the company menu, admin A is the test admin
(`api`) and company B a company this test makes through the company API (`api_company`, BC-TS-009 prior data 2). The
normal flow (steps 1, 3, 5, 8, 10) runs once; the steps that expect errors (2, 4, 6, 7, 9) run in ko and en
(tester/AGENTS.md §5.4). Each test makes its own users, notice and company B, so the tests run in parallel. Rows are
checked with SELECT only.
"""

from __future__ import annotations

from collections.abc import Callable
from typing import Any

import httpx
import pytest

from quro_tester.api import ApiClient, UserClient
from quro_tester.data import expect, expect_problem
from quro_tester.users import admin_user, create_user, menu_ids, new_password, ok, role_menus, roles

NOTICES = "/api/bc/notices"
COMPANY_SCREEN = "/bc/company"
NOT_AUTHOR = "BC-E-651"
CONFLICT = "Common-E-004"
NOT_FOUND = "Common-E-006"
FORBIDDEN = "Common-E-007"
MAX_LENGTH = "Validation.MaxLength"
# Domain Title200 (notice-board.md 1)
TITLE_MAX = 200
BODY = "TS12 body"

NOTICE_SQL = "SELECT title, pinned, author_user_id FROM bc_notice WHERE id = %s"
NOTICE_COUNT_SQL = "SELECT count(*) FROM bc_notice WHERE id = %s"
COMMENT_COUNT_SQL = "SELECT count(*) FROM bc_notice_comment WHERE notice_id = %s"


def _one(db, sql: str, *args) -> Any:
    with db.cursor() as cur:
        cur.execute(sql, args)
        return cur.fetchone()


def _role_without_pin(api: ApiClient, admin_role: int, company_menu: int) -> int:
    """A role in use, not the admin's, without Full Access on the company menu, so its users cannot pin (BC-BR-654)."""
    for role in roles(api):
        if role["id"] == admin_role:
            continue
        full = {m["menuId"]: m["fullAccess"] for m in role_menus(api, role["id"])}
        if full.get(company_menu) is not True:
            return role["id"]
    raise AssertionError("No role in use other than the admin's lacks Full Access on the company menu")


def _signed_in_user(
    api: ApiClient, user_client: Callable[..., UserClient], user_id: str, role_id: int, lang: str
) -> tuple[UserClient, int]:
    """Makes the user, changes the first password and signs in again (BC-BR-123). Returns the client and the user id."""
    p0, p1 = new_password(), new_password()
    created = create_user(api, user_id, p0, role_id)
    client = user_client(lang)
    ok(client.login(user_id, p0))
    ok(client.change_password(p0, p1))
    ok(client.login(user_id, p1))
    return client, created["id"]


def _users(
    api: ApiClient, user_client: Callable[..., UserClient], settings, run_id: str, tag: str, lang: str
) -> tuple[tuple[UserClient, int], tuple[UserClient, int]]:
    """Prior data 1: U1 and U2 with a role that cannot pin; admin A (the test admin) has company menu Full Access."""
    admin = admin_user(api, settings.user)
    company_menu = menu_ids(api, COMPANY_SCREEN)[COMPANY_SCREEN]
    admin_full = {m["menuId"]: m["fullAccess"] for m in role_menus(api, admin["roleId"])}
    assert admin_full.get(company_menu) is True, "the test admin has no Full Access on the company menu"
    role_id = _role_without_pin(api, admin["roleId"], company_menu)
    u1 = _signed_in_user(api, user_client, f"t{run_id}-{tag}1-{lang}".lower(), role_id, lang)
    u2 = _signed_in_user(api, user_client, f"t{run_id}-{tag}2-{lang}".lower(), role_id, lang)
    return u1, u2


def _write(client: ApiClient, title: str) -> httpx.Response:
    """A new notice is never pinned; pinning has its own request (BC-BR-654)."""
    return client.post(NOTICES, json={"title": title, "body": BODY})


def _read(client: ApiClient, notice_id: int) -> dict[str, Any]:
    return expect(client.get(f"{NOTICES}/{notice_id}"), 200)


def _change(client: ApiClient, notice: dict[str, Any], **changes: Any) -> httpx.Response:
    """PUT with only the fields of the update request: title, body and version (BC-BR-653), as read unless given."""
    request = {
        "title": notice["title"],
        "body": notice["body"],
        "version": notice["version"],
    }
    request.update(changes)
    return client.put(f"{NOTICES}/{notice['id']}", json=request)


def _pin(client: ApiClient, notice: dict[str, Any], pinned: bool) -> httpx.Response:
    """PUT .../pin: the pinned flag alone, with the version read (BC-BR-654, notice-board.md 3)."""
    return client.put(f"{NOTICES}/{notice['id']}/pin", json={"pinned": pinned, "version": notice["version"]})


def _delete(client: ApiClient, notice: dict[str, Any]) -> httpx.Response:
    return client.delete(f"{NOTICES}/{notice['id']}", params={"version": notice["version"]})


def _company_code(run_id: str, tag: str) -> str:
    """QB + the run ID's last 6 characters + a 2-character tag of the test: 10 characters, ^[A-Z0-9_-]+$."""
    return f"QB{run_id[-6:]}{tag}"


@pytest.mark.api
@pytest.mark.ts("BC-TS-012")
@pytest.mark.br("BC-BR-651")
@pytest.mark.br("BC-BR-653")
@pytest.mark.br("BC-BR-654")
@pytest.mark.br("BC-BR-655")
@pytest.mark.br("BC-BR-656")
def test_notice_written_commented_changed_pinned_and_deleted(api, user_client, db, settings, run_id, lang):
    (u1, u1_id), (u2, _) = _users(api, user_client, settings, run_id, "n", lang)
    title = f"TS12-{run_id}"

    # 1: any signed-in user writes a notice, without a menu permission; the author may change it (BC-BR-651)
    notice = expect(_write(u1, title), 201)
    assert notice["canEdit"] is True
    assert notice["authorUserId"] == u1_id
    assert _one(db, NOTICE_SQL, notice["id"])[2] == u1_id

    # 3: any signed-in user comments (BC-BR-655)
    expect(u2.post(f"{NOTICES}/{notice['id']}/comments", json={"body": f"{title} comment"}), 201)
    read = _read(u2, notice["id"])
    assert len(read["comments"]) == 1
    assert read["canEdit"] is False

    # 5: the author changes the title with the version read (BC-BR-653, 656)
    changed_title = f"{title} changed"
    changed = expect(_change(u1, notice, title=changed_title), 200)
    assert changed["title"] == changed_title
    assert _one(db, NOTICE_SQL, notice["id"])[0] == changed_title

    # 8: admin A, with Full Access on the company menu, pins it; it comes first in the list (BC-BR-654)
    pinned = expect(_pin(api, _read(api, notice["id"]), True), 200)
    assert pinned["pinned"] is True
    assert _one(db, NOTICE_SQL, notice["id"])[1] is True
    listed = expect(api.get(NOTICES, params={"page": 1, "pageSize": 1}), 200)
    assert [row["id"] for row in listed["items"]] == [notice["id"]]

    # 10: the author deletes it with the version read; the comments go with it (BC-BR-653)
    expect(_delete(u1, _read(u1, notice["id"])), 204)
    assert _one(db, NOTICE_COUNT_SQL, notice["id"])[0] == 0
    assert _one(db, COMMENT_COUNT_SQL, notice["id"])[0] == 0


@pytest.mark.api
@pytest.mark.ts("BC-TS-012")
@pytest.mark.br("BC-BR-651")
@pytest.mark.br("BC-BR-652")
@pytest.mark.br("BC-BR-653")
@pytest.mark.br("BC-BR-654")
@pytest.mark.br("BC-BR-656")
def test_notice_refused_for_long_title_other_user_old_version_pin_and_other_company(
    api, error_lang, user_client, api_company, db, settings, run_id
):
    lang = error_lang.lang
    (u1, _), (u2, _) = _users(api, user_client, settings, run_id, "e", lang)
    title = f"TS12-{run_id}"
    notice = expect(_write(u1, title), 201)

    # 2: a title of 201 characters is a field error (BC-BR-652, BC-BR-683)
    r = _write(u1, f"{title}-".ljust(TITLE_MAX + 1, "X"))
    errors = expect(r, 400).get("errors") or []
    assert errors, "400 without field errors"
    assert (errors[0]["column"], errors[0]["reason"]) == ("title", MAX_LENGTH)

    # 4: another user cannot change it; the title stays (BC-BR-653)
    expect_problem(_change(u2, notice, title=f"{title} by U2"), 403, NOT_AUTHOR)
    assert _one(db, NOTICE_SQL, notice["id"])[0] == title

    # 5 (prior to 6): the author changes it, so the version of step 1 is old
    changed_title = f"{title} changed"
    expect(_change(u1, notice, title=changed_title), 200)

    # 6: the version of step 1 again (BC-BR-656)
    expect_problem(_change(u1, notice, title=f"{title} again"), 409, CONFLICT)
    assert _one(db, NOTICE_SQL, notice["id"])[0] == changed_title

    # 7: the author without Full Access on the company menu cannot pin (BC-BR-654)
    expect_problem(_pin(u1, _read(u1, notice["id"]), True), 403, FORBIDDEN)
    assert _one(db, NOTICE_SQL, notice["id"])[1] is False

    # 9: company B's admin does not find company A's notice (BC-BR-651)
    b = api_company(_company_code(run_id, f"N{lang[0].upper()}"), lang)
    expect_problem(b.get(f"{NOTICES}/{notice['id']}"), 404, NOT_FOUND)

    # End: the author deletes the notice of this test
    expect(_delete(u1, _read(u1, notice["id"])), 204)
