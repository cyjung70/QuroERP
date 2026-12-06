"""Smoke tests: the session token works, and a request without one is refused."""

import pytest

from quro_tester.api import problem_code

ME = "/api/auth/me"


@pytest.mark.api
@pytest.mark.br("BC-BR-001")
@pytest.mark.br("BC-BR-008")
def test_me_with_session_token_returns_user(api, settings):
    r = api.get(ME)

    assert r.status_code == 200
    assert r.json()["userId"] == settings.user.strip().lower()
    assert r.json()["mustChangePassword"] is False


@pytest.mark.api
@pytest.mark.br("BC-BR-015")
def test_me_without_token_returns_401(error_lang):
    with error_lang.anonymous() as anonymous:
        r = anonymous.get(ME)

    assert r.status_code == 401
    assert problem_code(r) == "AUTH-006"
