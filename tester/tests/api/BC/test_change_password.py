"""BC-TS-002: a new user must change the password before anything else; the password rules and their order.

Passwords are made at run time and never appear in an assert message: checks on them compare to a bool first.
"""

from __future__ import annotations

import pytest

from quro_tester.api import CHANGE_PASSWORD, describe, problem_code
from quro_tester.users import ITEM_SCREEN, admin_user, auth_settings, create_user, new_password, role_with_screen

ITEMS = "/api/bc/items"
ME = "/api/auth/me"

# Default security settings the steps are written for (BC-BR-053, 054, 055)
DEFAULTS = {"passwordMinLength": 8, "passwordRequiredCategories": 3, "passwordHistoryCount": 3}
SEVEN_CHARS = "Ab1cdef"  # 3 kinds, one short of the minimum length
ONE_KIND = "abcdefghij"

USER_SQL = """
SELECT u.id, u.password_hash, u.must_change_password, u.password_changed_at
FROM sys_app_user u JOIN bc_company c ON c.id = u.company_id
WHERE c.company_code = %s AND u.userid = %s
"""
HISTORY_SQL = "SELECT count(*) FROM sys_password_history WHERE app_user_id = %s"


def _user(db, settings, user_id: str):
    with db.cursor() as cur:
        cur.execute(USER_SQL, (settings.company_code, user_id))
        row = cur.fetchone()
    assert row is not None, f"sys_app_user: no row for {user_id}"
    return row


@pytest.mark.api
@pytest.mark.serial
@pytest.mark.ts("BC-TS-002")
@pytest.mark.br("BC-BR-009")
@pytest.mark.br("BC-BR-051")
@pytest.mark.br("BC-BR-052")
@pytest.mark.br("BC-BR-053")
@pytest.mark.br("BC-BR-054")
@pytest.mark.br("BC-BR-055")
@pytest.mark.br("BC-BR-056")
@pytest.mark.br("BC-BR-058")
@pytest.mark.br("BC-BR-059")
@pytest.mark.br("BC-BR-123")
def test_change_password_first_login_forced_and_rules_checked_in_order(
    api, error_lang, user_client, db, settings, run_id
):
    lang = error_lang.lang
    setting = auth_settings(api)
    actual = {k: setting[k] for k in DEFAULTS}
    assert actual == DEFAULTS, "security settings are not the defaults this scenario is written for"

    admin = admin_user(api, settings.user)
    role_id = role_with_screen(api, ITEM_SCREEN, admin["roleId"])
    user_id = f"t{run_id}-u2-{lang}".lower()
    p0, p1, wrong = new_password(), new_password(), new_password()
    create_user(api, user_id, p0, role_id)

    client = user_client(lang)
    r = client.login(user_id, p0)
    assert r.status_code == 200, describe(r)
    must_change = r.json()["mustChangePassword"]
    assert must_change is True

    # 1: nothing but the password change and the session APIs before the change (BC-BR-009)
    r = client.get(ITEMS)
    assert (r.status_code, problem_code(r)) == (403, "AUTH-005"), describe(r)

    # 2
    r = client.get(ME)
    assert r.status_code == 200, describe(r)
    assert r.json()["userId"] == user_id

    app_user_id, hash_before, _, changed_before = _user(db, settings, user_id)

    # 3~7: the first broken rule in the order current → length → kinds → reuse → user ID (BC-BR-059)
    refused = [
        (wrong, SEVEN_CHARS, "AUTH-015"),
        (p0, SEVEN_CHARS, "AUTH-011"),
        (p0, ONE_KIND, "AUTH-012"),
        (p0, p0, "AUTH-013"),
        (p0, user_id.upper(), "AUTH-014"),
    ]
    for step, (current, new, code) in enumerate(refused, start=3):
        r = client.change_password(current, new)
        assert (r.status_code, problem_code(r)) == (400, code), f"step {step}: {describe(r)}"

    _, hash_after, must_change_db, _ = _user(db, settings, user_id)
    same_hash = hash_after == hash_before
    assert same_hash, "the password hash changed after a refused change"
    assert must_change_db is True

    # Without a session the password cannot change
    anonymous = user_client(lang)
    r = anonymous.post(CHANGE_PASSWORD, json={"currentPassword": p0, "newPassword": p1})
    assert r.status_code == 401, describe(r)

    # 8: the change goes through; this session goes on with a new token (BC-BR-058)
    r = client.change_password(p0, p1)
    assert r.status_code == 200, describe(r)
    _, _, must_change_db, changed_after = _user(db, settings, user_id)
    assert must_change_db is False
    assert changed_after is not None
    assert changed_before is None or changed_after > changed_before
    # Only the previous password P0 goes to the history; the current P1 stays on the user row (BC-BR-058)
    with db.cursor() as cur:
        cur.execute(HISTORY_SQL, (app_user_id,))
        assert cur.fetchone()[0] == 1

    # 9: the old password no longer signs in
    r = user_client(lang).login(user_id, p0)
    assert (r.status_code, problem_code(r)) == (401, "AUTH-002"), describe(r)

    # 10: the new one does, without a forced change, and the item list opens
    signed_in = user_client(lang)
    r = signed_in.login(user_id, p1)
    assert r.status_code == 200, describe(r)
    must_change = r.json()["mustChangePassword"]
    assert must_change is False
    r = signed_in.get(ITEMS)
    assert r.status_code == 200, describe(r)

    # 11: the previous password cannot come back (BC-BR-055)
    r = signed_in.change_password(p1, p0)
    assert (r.status_code, problem_code(r)) == (400, "AUTH-013"), describe(r)
