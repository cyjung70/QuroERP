"""Session fixtures and safety checks (tester/docs/architecture.md "Fixture", "테스트 DB", "국가").

The checks and the one login run once in the main process before any test, also under pytest-xdist: the workers get
the token from the main process, so the auth rate limit and the forced password change see a single sign-in.
"""

from __future__ import annotations

import re
import uuid
from collections.abc import Callable, Iterator
from pathlib import Path
from typing import Any

import httpx
import psycopg
import pytest
from playwright.sync_api import Browser, Page, Playwright, sync_playwright
from playwright.sync_api import expect as expect_ui

from quro_tester.api import ApiClient, AuthBudget, LoginError, UserClient, problem_code, sign_in
from quro_tester.browser import TIMEOUT_MS, artifact_path, new_context, sign_in_web
from quro_tester.config import Settings, SettingsError, load_env_file, load_settings
from quro_tester.data import (
    calculate_closing,
    cancel_closing,
    close_inventory,
    closing_state,
    ensure_base_codes,
    expect,
    inventory_setting,
    put_company,
    put_inventory_setting,
)
from quro_tester.db import UnsafeDatabaseError, connect
from quro_tester.users import admin_user, new_password, ok, role_assignment, roles, set_role_menus

LOCALIZATION = "/api/bc/localization"
ISSUE_REF = re.compile(r"#\d+")

# Runs at the end of the serial group: for a minute after it, auth requests from this IP are refused (BC-TS-004)
LAST_SCENARIOS = ("BC-TS-004",)

# Auth requests left under the rate limit for the session login and requests outside the shared budget
AUTH_RESERVE = 5

# The first admin of a company made by api_company (BC-TS-009 prior data 2)
COMPANY_ADMIN_ID = "adminb"
COMPANIES = "/api/bc/companies"

_TOKEN_KEY = "quro_token"
_RUN_ID_KEY = "quro_run_id"
_settings_key = pytest.StashKey[Settings]()
_token_key = pytest.StashKey[str]()
_run_id_key = pytest.StashKey[str]()
_reports_key = pytest.StashKey[dict[str, pytest.TestReport]]()


def _is_worker(config: pytest.Config) -> bool:
    return hasattr(config, "workerinput")


def _runs_tests(config: pytest.Config) -> bool:
    return not (config.option.collectonly or config.option.help or config.option.version)


def _prepare(config: pytest.Config) -> None:
    """Main process: settings, DB safety, one login, company country. Any failure stops the whole run."""
    try:
        settings = load_settings()
    except SettingsError as e:
        raise pytest.UsageError(str(e)) from None

    if settings.db is not None:
        try:
            connect(settings.db).close()
        except UnsafeDatabaseError as e:
            raise pytest.UsageError(str(e)) from None
        except psycopg.Error as e:
            raise pytest.UsageError(f"Cannot connect to the test DB: {type(e).__name__}") from None

    try:
        token = sign_in(settings)
    except LoginError as e:
        raise pytest.UsageError(str(e)) from None
    except httpx.HTTPError as e:
        raise pytest.UsageError(f"Cannot reach the API at {settings.api_url}: {type(e).__name__}") from None

    with ApiClient(settings.api_url, token, settings.default_lang) as client:
        r = client.get(LOCALIZATION)
    if r.status_code != 200:
        raise pytest.UsageError(f"GET {LOCALIZATION} -> {r.status_code} {problem_code(r) or ''}".strip())
    country = r.json().get("countryCode")
    if country != settings.country:
        raise pytest.UsageError(f"The test DB company country is {country}, but QURO_COUNTRY is {settings.country}")

    config.stash[_settings_key] = settings
    config.stash[_token_key] = token
    config.stash[_run_id_key] = "T" + uuid.uuid4().hex[:8].upper()


def pytest_configure(config: pytest.Config) -> None:
    load_env_file()
    if not _runs_tests(config):
        return
    if _is_worker(config):
        config.stash[_settings_key] = load_settings()
        config.stash[_token_key] = config.workerinput[_TOKEN_KEY]
        config.stash[_run_id_key] = config.workerinput[_RUN_ID_KEY]
    else:
        _prepare(config)


@pytest.hookimpl(optionalhook=True)
def pytest_configure_node(node) -> None:
    """pytest-xdist: hands the main process's token and run ID to each worker."""
    node.workerinput[_TOKEN_KEY] = node.config.stash[_token_key]
    node.workerinput[_RUN_ID_KEY] = node.config.stash[_run_id_key]


def pytest_collection_modifyitems(config: pytest.Config, items: list[pytest.Item]) -> None:
    """A skip or xfail is only for a known bug with a GitHub Issue number in its reason (tester/docs/qa/defects.md)."""
    offenders = []
    for item in items:
        for mark in item.iter_markers():
            if mark.name not in ("skip", "skipif", "xfail"):
                continue
            reason = mark.kwargs.get("reason", "")
            if mark.name == "skip" and not reason and mark.args:
                reason = str(mark.args[0])
            if not ISSUE_REF.search(str(reason)):
                offenders.append(f"{item.nodeid}: @pytest.mark.{mark.name} without a GitHub Issue number (#123)")
    if offenders:
        raise pytest.UsageError("\n".join(offenders))

    items.sort(key=_runs_last)


def _runs_last(item: pytest.Item) -> bool:
    """Sort key: the scenarios in LAST_SCENARIOS go after every other test (a stable sort keeps the rest in order)."""
    return any(str(a) in LAST_SCENARIOS for mark in item.iter_markers("ts") for a in mark.args)


@pytest.fixture(autouse=True)
def _country_only(request: pytest.FixtureRequest) -> None:
    """A test marked country('KR') runs only on a KR test DB; elsewhere it is skipped, which is no failure."""
    mark = request.node.get_closest_marker("country")
    if mark is None:
        return
    settings = request.config.stash[_settings_key]
    wanted = tuple(str(c).upper() for c in mark.args)
    if settings.country not in wanted:
        pytest.skip(f"Company country {'/'.join(wanted)} only; this test DB is {settings.country}")


@pytest.fixture(scope="session")
def settings(pytestconfig: pytest.Config) -> Settings:
    return pytestconfig.stash[_settings_key]


@pytest.fixture(scope="session")
def run_id(pytestconfig: pytest.Config) -> str:
    """Prefix of this run, for the business keys of test data (T + 8 hex characters)."""
    return pytestconfig.stash[_run_id_key]


@pytest.fixture(scope="session")
def db(settings: Settings) -> Iterator[psycopg.Connection]:
    """Read-only connection to the test DB, checked again (name ends with _test, read-only)."""
    if settings.db is None:
        pytest.fail("QURO_TEST_DB is not set; this test reads the test DB")
    conn = connect(settings.db)
    yield conn
    conn.close()


@pytest.fixture(scope="session")
def _session_api(pytestconfig: pytest.Config, settings: Settings, _auth_budget: AuthBudget) -> Iterator[ApiClient]:
    """The admin client. Its /api/auth/* requests, and those of its with_lang and anonymous clients, use the budget."""
    token = pytestconfig.stash[_token_key]
    with ApiClient(settings.api_url, token, settings.default_lang, _auth_budget) as client:
        yield client


@pytest.fixture
def lang(settings: Settings) -> str:
    """The default language: the first of QURO_LANGS."""
    return settings.default_lang


@pytest.fixture
def api(_session_api: ApiClient, lang: str) -> ApiClient:
    """The signed-in admin client (one login per run), Accept-Language = lang."""
    return _session_api


@pytest.fixture(params=["ko", "en"])
def error_lang(request: pytest.FixtureRequest, _session_api: ApiClient) -> Iterator[ApiClient]:
    """For tests that expect an error: the same token with Accept-Language ko, then en."""
    with _session_api.with_lang(request.param) as client:
        yield client


@pytest.fixture
def negative_stock_mode(request: pytest.FixtureRequest, _session_api: ApiClient) -> Iterator[str]:
    """Sets the negative stock mode given by indirect parametrization, and puts the original back after the test.

    It changes company-wide state, so only a serial test may use it (tester/AGENTS.md §4).
    """
    if request.node.get_closest_marker("serial") is None:
        pytest.fail("negative_stock_mode changes company-wide state: mark the test @pytest.mark.serial")
    mode = request.param
    original = inventory_setting(_session_api)["negativeStockMode"]
    put_inventory_setting(_session_api, negativeStockMode=mode)
    yield mode
    put_inventory_setting(_session_api, negativeStockMode=original)


# Company default billing flow the SD scenarios expect for new customers (BC-BR-316)
DEFAULT_BILLING_FLOW = "SHIP_AND_BILL"


@pytest.fixture
def billing_mode(request: pytest.FixtureRequest, _session_api: ApiClient) -> Iterator[Callable[[str], Any]]:
    """Gives a setter of the company default billing flow (PUT /api/bc/company defaultBillingFlow, BC-BR-316).

    The flow is SHIP_AND_BILL when the test starts, and goes back to SHIP_AND_BILL after it, also when it fails. The
    setter returns the PUT response, so a test can check the status. It changes company-wide state, so only a serial
    test may use it (tester/AGENTS.md §4).
    """
    if request.node.get_closest_marker("serial") is None:
        pytest.fail("billing_mode changes company-wide state: mark the test @pytest.mark.serial")

    def set_flow(flow: str) -> httpx.Response:
        return put_company(_session_api, defaultBillingFlow=flow)

    expect(set_flow(DEFAULT_BILLING_FLOW), 200)
    try:
        yield set_flow
    finally:
        expect(set_flow(DEFAULT_BILLING_FLOW), 200)


class InventoryClosing:
    """Month closing helpers of the inventory_closing fixture (architecture.md "Fixture"). Months are YYYY-MM."""

    # More months than a test DB made for one run can hold before last month
    MAX_PRIOR_MONTHS = 36

    def __init__(self, api: ApiClient) -> None:
        self._api = api

    def state(self) -> dict[str, Any]:
        return closing_state(self._api)

    def close_month(self, month: str, client: ApiClient | None = None) -> httpx.Response:
        """The scenario step "calculate -> close": the calculation, then the confirm with its costAdjustmentId.

        A refused calculation is the step's result, so its response comes back instead of the confirm's.
        """
        api = client or self._api
        calculated = calculate_closing(api, month)
        if calculated.status_code != 201:
            return calculated
        return close_inventory(api, month, calculated.json()["costAdjustmentId"])

    def close_until(self, month: str) -> None:
        """Closes month after month until nextTargetMonth is `month`; the first target month is not assumed."""
        for _ in range(self.MAX_PRIOR_MONTHS):
            target = self.state()["nextTargetMonth"]
            if target == month:
                return
            assert target is not None, f"No nextTargetMonth, cannot close up to {month}"
            assert target < month, f"nextTargetMonth is {target}, cannot close up to {month}"
            expect(self.close_month(target), 200)
        pytest.fail(f"More than {self.MAX_PRIOR_MONTHS} months to close before {month}")

    def cancel_all(self) -> None:
        """Cancels the closed months from the latest one until no month is closed."""
        for _ in range(self.MAX_PRIOR_MONTHS + 2):
            last = self.state()["lastClosedMonth"]
            if last is None:
                return
            expect(cancel_closing(self._api, last), 200)
        pytest.fail("Closed months are left after cancelling")


@pytest.fixture
def inventory_closing(request: pytest.FixtureRequest, _session_api: ApiClient) -> Iterator[InventoryClosing]:
    """Checks that no month is closed, gives the closing helpers, and cancels every closed month after the test.

    It changes company-wide state, so only a serial test may use it (tester/AGENTS.md §4).
    """
    if request.node.get_closest_marker("serial") is None:
        pytest.fail("inventory_closing changes company-wide state: mark the test @pytest.mark.serial")
    closing = InventoryClosing(_session_api)
    last = closing.state()["lastClosedMonth"]
    if last is not None:
        pytest.fail(f"Month {last} is already closed: an earlier test did not cancel its closing")
    yield closing
    closing.cancel_all()


@pytest.fixture(scope="session")
def base_codes(_session_api: ApiClient) -> dict[str, list[str]]:
    """Business data codes with at least two in use (TST1, TST2 added through PUT /api/bc/codes when short)."""
    return ensure_base_codes(_session_api)


@pytest.fixture(scope="session")
def _auth_budget(settings: Settings) -> AuthBudget:
    """One budget per process for every /api/auth/* request of the admin, anonymous and user clients."""
    return AuthBudget(settings.auth_rate_limit - AUTH_RESERVE)


@pytest.fixture
def user_client(settings: Settings, lang: str, _auth_budget: AuthBudget) -> Iterator[Callable[..., UserClient]]:
    """Makes clients for users the test creates, each with its own login and token (not the admin `api`).

    `user_client()` uses the default language, `user_client("en")` another one. Every client closes after the test.
    Their /api/auth/* requests share one budget under QURO_AUTH_RATE_LIMIT, so the serial auth tests are not refused.
    """
    clients: list[UserClient] = []

    def make(client_lang: str | None = None) -> UserClient:
        client = UserClient(settings, client_lang or lang, _auth_budget)
        clients.append(client)
        return client

    yield make
    for client in clients:
        client.close()


class CompanyClient(UserClient):
    """A client signed in as the first admin of a company the test made (api_company). It knows the company's id."""

    company_id: int


@pytest.fixture
def api_company(
    api: ApiClient, settings: Settings, lang: str, _auth_budget: AuthBudget
) -> Iterator[Callable[..., CompanyClient]]:
    """Makes a company through the company API and signs in as its first admin (architecture.md "Fixture").

    `api_company(code)` creates the company `code` (10 characters at most, ^[A-Z0-9_-]+$) with the test company's
    country and the first admin COMPANY_ADMIN_ID, signs in with the temporary password of the response and changes it
    once (BC-BR-009). The new company has only the `system` codes, so business data codes are made with
    ensure_base_codes. `api_company(code, "en")` uses another language. The passwords live only in memory. Every client
    closes after the test.
    """
    clients: list[CompanyClient] = []

    def make(code: str, client_lang: str | None = None) -> CompanyClient:
        request = {
            "companyCode": code,
            "name": f"{code} COMPANY",
            "countryCode": settings.country,
            "adminUserId": COMPANY_ADMIN_ID,
        }
        created = ok(api.post(COMPANIES, json=request), 201)
        client = CompanyClient(settings, client_lang or lang, _auth_budget, company_code=code)
        clients.append(client)
        client.company_id = created["id"]
        temporary = created["adminTempPassword"]
        signed_in = ok(client.login(COMPANY_ADMIN_ID, temporary))
        assert signed_in.get("mustChangePassword"), "The first admin of a new company must change the password"
        ok(client.change_password(temporary, new_password()))
        return client

    yield make
    for client in clients:
        client.close()


@pytest.fixture
def role_r(request: pytest.FixtureRequest, api: ApiClient, settings: Settings) -> Iterator[tuple[int, int]]:
    """(R, the admin's role): R is a role in use that is not the admin's (BC-TS-003). Its menus are put back at the end.

    Users of other tests may have R, so only a serial test may use it (tester/AGENTS.md §4).
    """
    if request.node.get_closest_marker("serial") is None:
        pytest.fail("role_r changes the menus of a shared role: mark the test @pytest.mark.serial")
    admin_role = admin_user(api, settings.user)["roleId"]
    others = [r["id"] for r in roles(api) if r["id"] != admin_role]
    assert others, "GET /api/sys/roles: no role in use other than the test admin's"
    role_id = others[0]
    saved = role_assignment(api, role_id)
    yield role_id, admin_role
    ok(set_role_menus(api, role_id, saved))
    assert role_assignment(api, role_id) == saved, "role R was not put back as it was"


@pytest.hookimpl(wrapper=True, tryfirst=True)
def pytest_runtest_makereport(item: pytest.Item, call: pytest.CallInfo[None]):
    """Keeps each phase's report on the item, so the `page` fixture knows at teardown whether the test failed."""
    report = yield
    item.stash.setdefault(_reports_key, {})[report.when] = report
    return report


def _failed(node: pytest.Item) -> bool:
    reports = node.stash.get(_reports_key, {})
    return any(r.failed for r in reports.values())


@pytest.fixture(scope="session")
def _playwright() -> Iterator[Playwright]:
    expect_ui.set_options(timeout=TIMEOUT_MS)
    with sync_playwright() as playwright:
        yield playwright


@pytest.fixture(scope="session")
def _browser(_playwright: Playwright) -> Iterator[Browser]:
    browser = _playwright.chromium.launch()
    yield browser
    browser.close()


@pytest.fixture(scope="session")
def _web_state(
    settings: Settings, _browser: Browser, _auth_budget: AuthBudget, tmp_path_factory: pytest.TempPathFactory
) -> Path:
    """One login screen sign-in per session (per xdist worker); the storage state file is reused by every `page`."""
    if settings.web_url is None:
        pytest.fail("QURO_WEB_URL is not set; E2E tests open the Blazor screens")
    state_file = tmp_path_factory.mktemp("web-auth") / "state.json"
    _auth_budget.take()
    sign_in_web(_browser, settings, state_file)
    return state_file


@pytest.fixture
def page(request: pytest.FixtureRequest, settings: Settings, _browser: Browser, _web_state: Path) -> Iterator[Page]:
    """A signed-in Playwright page on QURO_WEB_URL (home screen), in a new browser context per test.

    The context records a Playwright trace; when the test fails, its screenshot and trace go to reports/e2e/.
    """
    assert settings.web_url is not None
    context = new_context(_browser, settings.web_url, _web_state)
    context.tracing.start(screenshots=True, snapshots=True, sources=False)
    browser_page = context.new_page()
    browser_page.goto("/")
    expect_ui(browser_page.get_by_test_id("shell-top")).to_be_visible()
    yield browser_page
    try:
        if _failed(request.node):
            try:
                browser_page.screenshot(path=artifact_path(request.node.nodeid, ".png"), full_page=True)
            finally:
                context.tracing.stop(path=artifact_path(request.node.nodeid, "-trace.zip"))
        else:
            context.tracing.stop()
    finally:
        context.close()
