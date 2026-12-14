"""BC-TS-004: the auth API refuses more than L requests a minute from one IP (L = QURO_AUTH_RATE_LIMIT).

It runs last in the serial group (conftest LAST_SCENARIOS): for a minute after it, auth requests from this IP are
refused. It uses a client of its own, outside the user_client budget, and runs once in the default language.

The API counts in fixed one-minute windows that start at a time the test cannot see. So the test first uses up the
window it lands in, waits (with free, refused requests) until a new window opens, and checks the full window from its
start: L answers 401, then 429.
"""

from __future__ import annotations

import time

import httpx
import pytest

from quro_tester.api import LOGIN, TIMEOUT, describe, problem_code
from quro_tester.users import new_password

WINDOW = 60.0
UNKNOWN_LOG_SQL = """
SELECT count(*) FROM sys_user_login_log l JOIN bc_company c ON c.id = l.company_id
WHERE c.company_code = %s AND lower(trim(l.login_userid)) = %s
"""


@pytest.mark.api
@pytest.mark.serial
@pytest.mark.ts("BC-TS-004")
@pytest.mark.br("BC-BR-003")
@pytest.mark.br("BC-BR-004")
def test_auth_rate_limit_over_limit_returns_429_until_next_minute(settings, db, run_id):
    limit = settings.auth_rate_limit
    login_id = f"t{run_id}-rate".lower()
    body = {"companyCode": settings.company_code, "loginId": login_id, "password": new_password()}
    answers: list[tuple[int, str | None]] = []

    with httpx.Client(
        base_url=settings.api_url, timeout=TIMEOUT, headers={"Accept-Language": settings.default_lang}
    ) as client:

        def attempt() -> tuple[int, str | None]:
            r = client.post(LOGIN, json=body)
            answer = (r.status_code, problem_code(r))
            assert answer in ((401, "AUTH-002"), (429, "AUTH-008")), describe(r)
            answers.append(answer)
            return answer

        # 1a: within L + 1 requests a 429 comes, at the latest; earlier auth requests of this run count too
        first_429 = None
        for i in range(limit + 1):
            if attempt()[0] == 429:
                first_429 = i
                break
        assert first_429 is not None, f"no 429 within {limit + 1} requests"

        # 1b: it stays 429 until the window ends; refused requests do not use up the next window
        deadline = time.monotonic() + WINDOW + 5
        while attempt()[0] == 429:
            assert time.monotonic() < deadline, "still 429 more than a minute after the first one"
            time.sleep(1)

        # 1c: a new window has just started with the 401 above: L - 1 more are let through, then 429, and it stays so
        window = [attempt() for _ in range(limit)]
        assert window[: limit - 1] == [(401, "AUTH-002")] * (limit - 1)
        assert window[limit - 1 :] == [(429, "AUTH-008")]
        assert [attempt() for _ in range(3)] == [(429, "AUTH-008")] * 3

        # 2: after 61 seconds the limit is lifted
        time.sleep(61)
        assert attempt() == (401, "AUTH-002")

    # A refused request is turned away before the password check, so it leaves no failed-login history
    with db.cursor() as cur:
        cur.execute(UNKNOWN_LOG_SQL, (settings.company_code, login_id))
        logged = cur.fetchone()[0]
    assert logged == answers.count((401, "AUTH-002"))
