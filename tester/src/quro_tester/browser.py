"""Playwright helpers of the `page` fixture (tester/docs/architecture.md "Fixture": page, "리포트").

The test user signs in to the Blazor app once per session through the login screen; the browser storage state (the
auth cookie) is saved to a temporary file and every test's new browser context starts from it. The file is never
written under reports/ and never printed. A failed E2E test leaves a screenshot and a Playwright trace in
reports/e2e/.

Browsers are installed once with `uv run playwright install chromium` (CI: the tester job).
"""

from __future__ import annotations

import re
from pathlib import Path

from playwright.sync_api import Browser, BrowserContext, expect

from quro_tester.config import Settings

REPORTS = Path(__file__).resolve().parents[2] / "reports"
E2E_REPORTS = REPORTS / "e2e"
LOGIN_PATH = "/bc/login"
VIEWPORT = {"width": 1600, "height": 1000}
# Blazor Server draws after the circuit is up and after API calls: longer than Playwright's 5-second default
TIMEOUT_MS = 15_000

_UNSAFE = re.compile(r"[^A-Za-z0-9_.-]+")


def new_context(browser: Browser, web_url: str, storage_state: Path | None = None) -> BrowserContext:
    context = browser.new_context(
        base_url=web_url,
        viewport=VIEWPORT,
        ignore_https_errors=True,
        storage_state=str(storage_state) if storage_state else None,
    )
    context.set_default_timeout(TIMEOUT_MS)
    return context


def sign_in_web(browser: Browser, settings: Settings, state_file: Path) -> None:
    """Signs in through the login screen and saves the storage state. The user's password was already changed by
    the session API login (conftest.py), so no forced change comes up here."""
    if settings.web_url is None:
        raise ValueError("QURO_WEB_URL is not set")
    context = new_context(browser, settings.web_url)
    try:
        page = context.new_page()
        page.goto(LOGIN_PATH)
        page.get_by_test_id("login-header-company-code").fill(settings.company_code)
        page.get_by_test_id("login-header-user-id").fill(settings.user)
        page.get_by_test_id("login-header-password").fill(settings.password)
        page.get_by_test_id("login-toolbar-login").click()
        expect(page.get_by_test_id("shell-top")).to_be_visible(timeout=TIMEOUT_MS)
        context.storage_state(path=str(state_file))
    finally:
        context.close()


def artifact_path(nodeid: str, suffix: str) -> Path:
    """reports/e2e/<test node id with unsafe characters replaced><suffix>."""
    E2E_REPORTS.mkdir(parents=True, exist_ok=True)
    return E2E_REPORTS / f"{_UNSAFE.sub('_', nodeid).strip('_')}{suffix}"
