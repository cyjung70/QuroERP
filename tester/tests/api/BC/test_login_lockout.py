"""BC-TS-001: lock after N failed logins, refused while locked, unlock by the admin; HTTPS only.

Passwords are made at run time and never appear in an assert message: checks on them compare to a bool first.
"""

from __future__ import annotations

from datetime import timedelta

import httpx
import pytest

from quro_tester.api import LOGIN, describe, problem_code
from quro_tester.users import USERS, admin_user, auth_settings, create_user, new_password

USER_SQL = """
SELECT u.id, u.failed_count, u.locked_until, u.locked_until - now(), u.last_login_at
FROM sys_app_user u JOIN bc_company c ON c.id = u.company_id
WHERE c.company_code = %s AND u.userid = %s
"""
LOG_SQL = "SELECT event_type, success, result_code FROM sys_user_login_log WHERE app_user_id = %s ORDER BY id"
UNKNOWN_LOG_SQL = """
SELECT count(*) FROM sys_user_login_log l JOIN bc_company c ON c.id = l.company_id
WHERE c.company_code = %s AND lower(trim(l.login_userid)) = %s AND l.app_user_id IS NULL
"""
UNKNOWN_USER_SQL = "SELECT count(*) FROM sys_app_user WHERE userid = %s"
USER_TEXT_SQL = "SELECT row_to_json(u)::text FROM sys_app_user u WHERE id = %s"
LOG_TEXT_SQL = """
SELECT row_to_json(l)::text FROM sys_user_login_log l
WHERE l.app_user_id = %s OR lower(trim(l.login_userid)) = %s
"""
# Development only (Program.cs): Swagger reads this document without sign-in. It tells the environment apart
DEVELOPMENT_ONLY = "/swagger/v1/swagger.json"


def _user(db, settings, user_id: str):
    with db.cursor() as cur:
        cur.execute(USER_SQL, (settings.company_code, user_id))
        row = cur.fetchone()
    assert row is not None, f"sys_app_user: no row for {user_id}"
    return row


def _scalar(db, sql: str, *args):
    with db.cursor() as cur:
        cur.execute(sql, args)
        return cur.fetchone()[0]


def _texts(db, sql: str, *args) -> list[str]:
    with db.cursor() as cur:
        cur.execute(sql, args)
        return [r[0] for r in cur.fetchall()]


def _problem(r: httpx.Response) -> tuple[int, str | None]:
    return r.status_code, problem_code(r)


@pytest.mark.api
@pytest.mark.serial
@pytest.mark.ts("BC-TS-001")
@pytest.mark.br("BC-BR-002")
@pytest.mark.br("BC-BR-004")
@pytest.mark.br("BC-BR-005")
@pytest.mark.br("BC-BR-006")
@pytest.mark.br("BC-BR-016")
@pytest.mark.br("BC-BR-123")
@pytest.mark.br("BC-BR-128")
def test_login_failures_lock_account_until_admin_unlocks(api, error_lang, user_client, db, settings, run_id):
    lang = error_lang.lang
    setting = auth_settings(api)
    n = setting["maxFailedAttempts"]
    lockout = timedelta(minutes=setting["lockoutMinutes"])
    assert n >= 2, "maxFailedAttempts must be 2 or more for this scenario"

    admin = admin_user(api, settings.user)
    user_id = f"t{run_id}-u1-{lang}".lower()
    unknown_id = f"t{run_id}-none-{lang}".lower()
    p0, wrong = new_password(), new_password()
    user = create_user(api, user_id, p0, admin["roleId"])
    client = user_client(lang)

    # 1: typed with spaces and in upper case, found trimmed and in lower case (BC-BR-002)
    typed = f"  {user_id.upper()} "
    first = []
    for _ in range(n - 1):
        r = client.login(typed, wrong)
        assert _problem(r) == (401, "AUTH-002"), describe(r)
        first.append(r)
    assert _user(db, settings, user_id)[1] == n - 1

    # 2: the N-th failure locks
    r = client.login(user_id, wrong)
    assert _problem(r) == (423, "AUTH-003"), describe(r)
    args = r.json().get("args")
    assert args, "AUTH-003 has no args (the time the lock ends)"
    _, failed, locked_until, remaining, _ = _user(db, settings, user_id)
    assert failed == n
    assert locked_until is not None
    assert lockout - timedelta(minutes=2) <= remaining <= lockout

    # 3: refused while locked, even with the right password; the attempt is not counted
    r = client.login(user_id, p0)
    assert _problem(r) == (423, "AUTH-003"), describe(r)
    _, failed3, locked_until3, _, _ = _user(db, settings, user_id)
    assert (failed3, locked_until3) == (n, locked_until)

    # 4: an unknown ID answers like a wrong password, so it does not tell whether the ID exists
    r = client.login(unknown_id, wrong)
    assert _problem(r) == (401, "AUTH-002"), describe(r)
    assert sorted(r.json()) == sorted(first[0].json())
    assert _scalar(db, UNKNOWN_LOG_SQL, settings.company_code, unknown_id) == 1
    assert _scalar(db, UNKNOWN_USER_SQL, unknown_id) == 0

    # 5: the admin unlocks
    r = api.post(f"{USERS}/{user['id']}/unlock")
    assert r.status_code == 204, describe(r)
    _, failed5, locked_until5, _, last_login5 = _user(db, settings, user_id)
    assert (failed5, locked_until5) == (0, None)

    # 6: signs in; a new user must change the password (BC-BR-123)
    login6 = client.login(user_id, p0)
    assert login6.status_code == 200, describe(login6)
    must_change = login6.json()["mustChangePassword"]
    assert must_change is True
    _, failed6, _, _, last_login6 = _user(db, settings, user_id)
    assert failed6 == 0
    assert last_login6 is not None
    assert last_login5 is None or last_login6 > last_login5

    events = _events(db, user["id"])
    assert events == [
        *[("LOGIN_FAIL", False, "AUTH-002")] * (n - 1),
        ("LOCKED", False, "AUTH-003"),
        ("LOGIN_FAIL", False, "AUTH-003"),
        ("UNLOCK", None, None),
        ("LOGIN_OK", True, None),
    ]

    # No text column of the user or the login history holds a password (BC-BR-016)
    texts = _texts(db, USER_TEXT_SQL, user["id"]) + _texts(db, LOG_TEXT_SQL, user["id"], unknown_id)
    leaked = any(p0 in t or wrong in t for t in texts)
    assert not leaked, "a password string is stored in sys_app_user or sys_user_login_log"


def _development(settings) -> bool:
    with httpx.Client(base_url=settings.api_url, timeout=30.0) as anonymous:
        return anonymous.get(DEVELOPMENT_ONLY).status_code == 200


@pytest.mark.api
@pytest.mark.serial
@pytest.mark.ts("BC-TS-001")
def test_http_login_redirects_to_https(settings):
    # 7: HTTP is sent to HTTPS, the redirect not followed (login.md security)
    if settings.api_http_url is None:
        pytest.skip("QURO_API_HTTP_URL is not set: the HTTP to HTTPS redirect is not checked")
    with httpx.Client(timeout=30.0, follow_redirects=False) as http:
        r = http.get(f"{settings.api_http_url}{LOGIN}")
    assert r.status_code in (307, 308), describe(r)
    assert r.headers.get("location", "").startswith("https://"), "the redirect does not go to https://"


@pytest.mark.api
@pytest.mark.serial
@pytest.mark.ts("BC-TS-001")
def test_login_response_has_hsts(api, user_client, settings, run_id):
    # 8: the response of a successful login (step 6) has HSTS, outside Development (ASP.NET Core sends none there)
    if not settings.api_url.lower().startswith("https://"):
        # RFC 6797 7.2: HSTS is sent over HTTPS only, and the test stack serves plain HTTP (DevelopmentHttp)
        pytest.skip("The API address is not https://: HSTS is sent over HTTPS only")
    if _development(settings):
        pytest.skip("Development environment: ASP.NET Core sends no Strict-Transport-Security header")
    admin = admin_user(api, settings.user)
    user_id = f"t{run_id}-u1-hsts".lower()
    p0 = new_password()
    create_user(api, user_id, p0, admin["roleId"])
    r = user_client().login(user_id, p0)
    assert r.status_code == 200, describe(r)
    assert "strict-transport-security" in r.headers, "no Strict-Transport-Security header"


def _events(db, app_user_id: int) -> list[tuple[str, bool | None, str | None]]:
    """Login history of the user in time order. UNLOCK is written by the admin, so its success is not checked."""
    with db.cursor() as cur:
        cur.execute(LOG_SQL, (app_user_id,))
        rows = cur.fetchall()
    return [(e, None if e == "UNLOCK" else s, None if e == "UNLOCK" else c) for e, s, c in rows]
