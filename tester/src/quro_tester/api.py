"""httpx client for the QuroERP REST API: one login per session, Bearer token, Accept-Language, Problem Details."""

from __future__ import annotations

import time
from collections import deque
from typing import Any

import httpx

from quro_tester.config import Settings

AUTH_PREFIX = "/api/auth/"
LOGIN = "/api/auth/login"
CHANGE_PASSWORD = "/api/auth/change-password"
SCREEN_ACCESS = "/api/auth/screen-access"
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


def describe(response: httpx.Response) -> str:
    """Method, path, status and error code of a response, for assert messages. Never a body, password or token."""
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
        raise LoginError(f"Login of the test user failed: {describe(r)}")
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
            raise LoginError(f"Password change of the test user failed: {describe(r)}")
        body = _login(client, settings, settings.password)
        if body.get("mustChangePassword"):
            raise LoginError("The test user still has to change the password after the change")
        return body["accessToken"]


def counts_for_rate_limit(request: httpx.Request) -> bool:
    """True for an /api/auth/* request the rate limit counts; GET /api/auth/screen-access is not limited."""
    path = request.url.path
    if not path.startswith(AUTH_PREFIX):
        return False
    return not (request.method == "GET" and path == SCREEN_ACCESS)


class ApiClient(httpx.Client):
    """A client with the session token. `with_lang` gives a client for another Accept-Language on the same token.

    With an AuthBudget, each /api/auth/* request the rate limit counts first takes a place in it, and a request refused
    with 429 AUTH-008 is sent again once after the window ends (tester/docs/architecture.md). Clients made by
    `with_lang` and `anonymous` share the same budget.
    """

    def __init__(self, base_url: str, token: str | None, lang: str, budget: AuthBudget | None = None) -> None:
        headers = {"Accept-Language": lang}
        if token is not None:
            headers["Authorization"] = f"Bearer {token}"
        super().__init__(base_url=base_url, headers=headers, timeout=TIMEOUT)
        self._token = token
        self.lang = lang
        self._budget = budget
        if budget is not None:
            self.event_hooks["request"].append(self._count_auth)

    def _count_auth(self, request: httpx.Request) -> None:
        if self._budget is not None and counts_for_rate_limit(request):
            self._budget.take()

    def send(self, request: httpx.Request, **kwargs: Any) -> httpx.Response:
        """Sends again once after the window ends when a budgeted auth request is refused with 429 AUTH-008.

        The budget counts this process only: other xdist workers, or the parallel group just before the serial one,
        may have used up the API's current one-minute window. The rate limit itself is checked by BC-TS-004 with a
        client of its own, so no test of a budgeted client expects AUTH-008.
        """
        response = super().send(request, **kwargs)
        if (
            self._budget is not None
            and counts_for_rate_limit(request)
            and response.status_code == 429
            and problem_code(response) == "AUTH-008"
        ):
            response.close()
            time.sleep(AuthBudget.WINDOW + 1)
            response = super().send(request, **kwargs)
        return response

    def with_lang(self, lang: str) -> ApiClient:
        return ApiClient(str(self.base_url), self._token, lang, self._budget)

    def anonymous(self) -> ApiClient:
        """The same address, language and auth budget without a token."""
        return ApiClient(str(self.base_url), None, self.lang, self._budget)


class AuthBudget:
    """Keeps the test's own /api/auth/* requests under the per-IP rate limit (BC-BR-003).

    The admin, anonymous and user clients of a process share one budget. The API counts auth requests in fixed
    one-minute windows. When no 60-second span holds more than `limit` of these requests, no window can either, so when
    the budget is used up a request waits for the next window: until the oldest one in the last 60 seconds is old
    enough.
    """

    WINDOW = 60.0

    def __init__(self, limit: int) -> None:
        self.limit = max(1, limit)
        self._sent: deque[float] = deque()

    def take(self) -> None:
        now = time.monotonic()
        while self._sent and now - self._sent[0] >= self.WINDOW:
            self._sent.popleft()
        if len(self._sent) >= self.limit:
            time.sleep(self.WINDOW - (now - self._sent[0]) + 0.5)
            return self.take()
        self._sent.append(time.monotonic())
        return None


class UserClient(ApiClient):
    """A client of its own for a user the test creates: its login and token are separate from the admin `api`.

    Each /api/auth/* request first takes a place in the shared AuthBudget. The token is kept only in the headers.
    """

    _budget: AuthBudget

    def __init__(self, settings: Settings, lang: str, budget: AuthBudget, company_code: str | None = None) -> None:
        super().__init__(settings.api_url, None, lang, budget)
        # Another company's code signs in to that company (BC-TS-009); the default is the test company
        self.company_code = company_code or settings.company_code
        self._settings = settings

    def signed_out(self) -> UserClient:
        """A new client of the same company, language and auth budget, not signed in. The caller closes it."""
        return UserClient(self._settings, self.lang, self._budget, self.company_code)

    def login(self, login_id: str, password: str) -> httpx.Response:
        """POST /api/auth/login to the client's company. On 200 the token is used for the next requests."""
        r = self.post(
            LOGIN,
            json={"companyCode": self.company_code, "loginId": login_id, "password": password, "language": self.lang},
        )
        if r.status_code == 200:
            self.headers["Authorization"] = f"Bearer {r.json()['accessToken']}"
        return r

    def change_password(self, current: str, new: str) -> httpx.Response:
        """POST /api/auth/change-password. On 200 the session goes on with the new token (BC-BR-058)."""
        r = self.post(CHANGE_PASSWORD, json={"currentPassword": current, "newPassword": new})
        if r.status_code == 200:
            self.headers["Authorization"] = f"Bearer {r.json()['accessToken']}"
        return r
