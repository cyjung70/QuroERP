"""httpx client for the QuroERP REST API: one login per session, Bearer token, Accept-Language, Problem Details."""

from __future__ import annotations

from typing import Any

import httpx

from quro_tester.config import Settings

LOGIN = "/api/auth/login"
CHANGE_PASSWORD = "/api/auth/change-password"
TIMEOUT = httpx.Timeout(30.0)


class LoginError(Exception):
    """The test user could not sign in. The message has the status and error code, never a password or token."""


def problem_code(response: httpx.Response) -> str | None:
    """The Problem Details `code` of an error response, or None when the body has none."""
    if "json" not in response.headers.get("content-type", ""):
        return None
    try:
        body = response.json()
    except ValueError:
        return None
    return body.get("code") if isinstance(body, dict) else None


def _describe(response: httpx.Response) -> str:
    request = response.request
    return f"{request.method} {request.url.path} -> {response.status_code} {problem_code(response) or ''}".strip()


def _login(client: httpx.Client, settings: Settings, password: str) -> dict[str, Any]:
    body = {
        "companyCode": settings.company_code,
        "loginId": settings.user,
        "password": password,
        "language": settings.default_lang,
    }
    r = client.post(LOGIN, json=body)
    if r.status_code != 200:
        raise LoginError(f"Login of the test user failed: {_describe(r)}")
    return r.json()


def sign_in(settings: Settings) -> str:
    """Signs the test user in to the test company (QURO_COMPANY_CODE) and returns the access token.

    A new test DB has the user with the initial password and a forced change (BC-BR-009): the first login with
    QURO_TEST_PASSWORD fails, so the initial password is tried and changed to QURO_TEST_PASSWORD, then the user signs
    in again.
    """
    with httpx.Client(base_url=settings.api_url, timeout=TIMEOUT) as client:
        try:
            body = _login(client, settings, settings.password)
        except LoginError:
            if settings.initial_password is None:
                raise
            body = _login(client, settings, settings.initial_password)
            current = settings.initial_password
        else:
            current = settings.password

        if not body.get("mustChangePassword"):
            return body["accessToken"]

        r = client.post(
            CHANGE_PASSWORD,
            json={"currentPassword": current, "newPassword": settings.password},
            headers={"Authorization": f"Bearer {body['accessToken']}"},
        )
        if r.status_code != 200:
            raise LoginError(f"Password change of the test user failed: {_describe(r)}")
        body = _login(client, settings, settings.password)
        if body.get("mustChangePassword"):
            raise LoginError("The test user still has to change the password after the change")
        return body["accessToken"]


class ApiClient(httpx.Client):
    """A client with the session token. `with_lang` gives a client for another Accept-Language on the same token."""

    def __init__(self, base_url: str, token: str | None, lang: str) -> None:
        headers = {"Accept-Language": lang}
        if token is not None:
            headers["Authorization"] = f"Bearer {token}"
        super().__init__(base_url=base_url, headers=headers, timeout=TIMEOUT)
        self._token = token
        self.lang = lang

    def with_lang(self, lang: str) -> ApiClient:
        return ApiClient(str(self.base_url), self._token, lang)

    def anonymous(self) -> ApiClient:
        """The same address and language without a token."""
        return ApiClient(str(self.base_url), None, self.lang)
