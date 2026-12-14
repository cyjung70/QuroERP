"""S (single form) Page Object (tester/docs/architecture.md "검사 방법").

The shell opens a screen through the top bar module menu, the side menu and the screen tab
(docs/architecture/app-shell.md).
Fields are read from the DOM only: a field is the `.quro-field` element with the input's `data-testid` (on the field
element itself or on its input), its required state is the `quro-field-required` class with the `.quro-required` marker.
No pixel snapshots. A screen Page Object (for example CustomerPage) only adds its own test IDs and menu codes.

Field policies arrive after the form is drawn, so the checks are Playwright `expect` assertions that wait for the state.
"""

from __future__ import annotations

import re

from playwright.sync_api import Locator, Page, expect

REQUIRED_CLASS = "quro-field-required"
REQUIRED_MARKER = ".quro-required"
_REQUIRED = re.compile(rf"(^|\s){REQUIRED_CLASS}(\s|$)")
SEARCH_ATTEMPTS = 3
SEARCH_ATTEMPT_TIMEOUT_MS = 5_000


def switch_language(page: Page, lang: str) -> None:
    """Changes the UI language with the top bar language select; the page reloads in that culture (html lang)."""
    language = page.get_by_test_id("shell-language")
    if language.input_value() != lang:
        language.select_option(lang)
    expect(page.locator("html")).to_have_attribute("lang", lang)
    expect(page.get_by_test_id("shell-top")).to_be_visible()


class SinglePage:
    """An S screen: `test_id` is the QuroSingleForm TestId, `module` and `menu` the menu codes of its top bar module
    and its side menu item (sys_menu.menu_code, e.g. G3SD and G3SD01)."""

    def __init__(self, page: Page, test_id: str, module: str, menu: str) -> None:
        self.page = page
        self.test_id = test_id
        self.module = module.lower()
        self.menu = menu.lower()

    # Shell navigation

    @property
    def pane(self) -> Locator:
        """The screen's tab pane: every locator of the screen is inside it, so another open tab never matches."""
        return self.page.get_by_test_id(f"shell-pane-{self.menu}")

    @property
    def screen(self) -> Locator:
        return self.pane.get_by_test_id(self.test_id)

    def open(self) -> SinglePage:
        """Top bar module menu -> side menu item -> the screen's tab is active and the form is drawn."""
        self.page.get_by_test_id(f"shell-module-{self.module}").click()
        self.page.get_by_test_id(f"shell-nav-item-{self.menu}").click()
        expect(self.page.get_by_test_id(f"shell-tab-{self.menu}")).to_have_attribute("aria-selected", "true")
        expect(self.screen).to_be_visible()
        expect(self.part("toolbar")).to_be_visible()
        return self

    # Form

    def tid(self, part: str) -> str:
        """The test ID of a frame part: `{test_id}-{part}` (toolbar, header, doc-no, message …)."""
        return f"{self.test_id}-{part}"

    def part(self, part: str) -> Locator:
        return self.pane.get_by_test_id(self.tid(part))

    def toolbar_button(self, command: str) -> Locator:
        """A command bar button: search, previous, next, new, save, delete … (disabled, never hidden)."""
        return self.part(f"toolbar-{command}")

    def new(self) -> SinglePage:
        """New record: the command bar New, then an empty header with the new-record title."""
        self.toolbar_button("new").click()
        expect(self.part("header")).to_be_visible()
        expect(self.part("doc-no")).to_be_visible()
        return self

    def search(self, field_test_id: str, value: str) -> SinglePage:
        """Types the key into a search condition and runs the command bar Search; the loaded record's code is shown.

        The tab is prerendered: until the Blazor circuit connects, typing and clicks are lost, so a search that shows
        nothing is tried again (at most SEARCH_ATTEMPTS times).
        """
        box = self.pane.get_by_test_id(field_test_id)
        for attempt in range(1, SEARCH_ATTEMPTS + 1):
            box.fill(value)
            box.press("Tab")
            self.toolbar_button("search").click()
            try:
                expect(self.part("doc-no")).to_have_text(value, timeout=SEARCH_ATTEMPT_TIMEOUT_MS)
                return self
            except AssertionError:
                if attempt == SEARCH_ATTEMPTS:
                    raise
        return self

    def message(self) -> Locator:
        return self.part("message")

    # Fields

    def element(self, test_id: str) -> Locator:
        """The element with the test ID (a field, a section or a grid)."""
        return self.pane.get_by_test_id(test_id)

    def field(self, test_id: str) -> Locator:
        """The `.quro-field` element of an input: it carries the test ID, or holds the input that does."""
        selector = f'.quro-field[data-testid="{test_id}"], .quro-field:has([data-testid="{test_id}"])'
        return self.pane.locator(selector).first

    def expect_shown(self, test_id: str) -> None:
        expect(self.element(test_id).first).to_be_visible()

    def expect_absent(self, test_id: str) -> None:
        """Not drawn at all (a HIDDEN field is not rendered, BC-BR-430)."""
        expect(self.element(test_id)).to_have_count(0)

    def expect_required(self, test_id: str) -> None:
        field = self.field(test_id)
        expect(field).to_have_class(_REQUIRED)
        expect(field.locator(REQUIRED_MARKER)).to_have_count(1)

    def expect_not_required(self, test_id: str) -> None:
        field = self.field(test_id)
        expect(field).not_to_have_class(_REQUIRED)
        expect(field.locator(REQUIRED_MARKER)).to_have_count(0)

    def is_shown(self, test_id: str) -> bool:
        return self.element(test_id).count() > 0 and self.element(test_id).first.is_visible()

    def is_required(self, test_id: str) -> bool:
        field = self.field(test_id)
        classes = (field.get_attribute("class") or "").split()
        return REQUIRED_CLASS in classes and field.locator(REQUIRED_MARKER).count() > 0
