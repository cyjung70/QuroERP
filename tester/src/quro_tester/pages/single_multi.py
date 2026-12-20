"""SM (header + lines, the entry frame) Page Object (tester/docs/architecture.md "검사 방법").

The frame parts are found by their test IDs (docs/architecture/entry-frame.md 8): `{screen}-title`, `-doc-no`,
`-status-chip`, `-toolbar`, `-header`, `-totals`, `-line`, `-audit`, `-message`. Command bar buttons are never
hidden, so the checks read their `disabled` state. There is no search area: Search (F3) opens the document find
dialog `-find`.

The line grid and the dialog lists are the QuroGrid package: the grid is found by its wrapper's `data-testid`, a row by
`data-row` (the row key) and a cell by `data-field`. A cell is edited by double-click, typing into its `.quro-editor`
and Tab (Tab commits without adding a row; Enter moves down). The empty input row below the last line (`quro-input-row`,
`data-row="0"`) is not a line: the row list leaves it out. A screen Page Object only adds its menu codes
and its own test IDs; navigation and the field checks are SinglePage's.
"""

from __future__ import annotations

import re
from collections.abc import Iterator
from contextlib import contextmanager

from playwright.sync_api import Dialog, Locator, expect

from quro_tester.pages.single import SEARCH_ATTEMPT_TIMEOUT_MS, SEARCH_ATTEMPTS, SinglePage

# The input row (QuroGrid 0.6) is drawn below the last line but is not a line until a value is committed in it
ROWS = ".quro-body [role=row][data-row]:not(.quro-input-row)"
EDITOR = ".quro-editor"
SELECT_FIELD = "select"
APP_CONFIRM = "confirm-dialog"
# A save may ask questions one after another (ship-to, price level, credit limit); each is answered no by default
APP_CONFIRM_WAIT_MS = 1_500
DANGER_CLASS = re.compile(r"(^|\s)quro-totals-danger(\s|$)")


def exact(text: str) -> re.Pattern[str]:
    """A whole-text match for `has_text` (a cell or a list cell holds only this value)."""
    return re.compile(rf"^\s*{re.escape(text)}\s*$")


class QuroGrid:
    """A QuroGrid package grid inside the element with the test ID (TODO(QuroGrid-R3): rows take no test id yet)."""

    def __init__(self, root: Locator) -> None:
        self.root = root

    @property
    def rows(self) -> Locator:
        return self.root.locator(ROWS)

    def row(self, field: str, value: str) -> Locator:
        """The row whose cell `field` shows exactly `value` (e.g. the item code or the document number)."""
        return self.rows.filter(has=self.root.page.locator(f'[data-field="{field}"]', has_text=exact(value)))

    def row_key(self, row: Locator) -> str:
        key = row.get_attribute("data-row")
        assert key is not None, "A QuroGrid row without data-row"
        return key

    def by_key(self, key: str) -> Locator:
        return self.root.locator(f'.quro-body [role=row][data-row="{key}"]')

    @staticmethod
    def cell(row: Locator, field: str) -> Locator:
        return row.locator(f'[data-field="{field}"]')

    def select(self, row: Locator, field: str) -> None:
        """Makes the row current by clicking a cell that has no editor (the row commands act on the current row)."""
        self.cell(row, field).click()
        expect(self.cell(row, field)).to_have_attribute("aria-selected", "true")

    def edit(self, row: Locator, field: str, value: str) -> None:
        """Double-click opens the cell editor; the value is typed and committed with Tab."""
        cell = self.cell(row, field)
        cell.dblclick()
        editor = cell.locator(EDITOR)
        expect(editor).to_be_visible()
        editor.fill(value)
        editor.press("Tab")
        expect(editor).to_have_count(0)

    def click_select(self, row: Locator) -> None:
        """The Select button column of a dialog list (QuroListGrid SelectField)."""
        self.cell(row, SELECT_FIELD).click()


class LookupDialog:
    """A QuroLookupDialog: keyword, Search, a QuroGrid list with a Select button per row."""

    def __init__(self, scope: Locator, test_id: str) -> None:
        self.scope = scope
        self.test_id = test_id

    @property
    def root(self) -> Locator:
        return self.scope.get_by_test_id(self.test_id)

    @property
    def grid(self) -> QuroGrid:
        return QuroGrid(self.scope.get_by_test_id(f"{self.test_id}-grid"))

    def search(self, keyword: str | None = None) -> QuroGrid:
        expect(self.root).to_be_visible()
        self.scope.get_by_test_id(f"{self.test_id}-keyword").fill(keyword or "")
        self.scope.get_by_test_id(f"{self.test_id}-search").click()
        return self.grid

    def pick(self, field: str, value: str) -> None:
        """Selects the row whose cell shows the value; the dialog closes."""
        row = self.grid.row(field, value)
        expect(row).to_have_count(1)
        self.grid.click_select(row)
        expect(self.root).to_have_count(0)


class SingleMultiPage(SinglePage):
    """An SM screen on the entry frame: `test_id` is the QuroHeaderDetail TestId (e.g. sales-order)."""

    # Title bar, totals, lines

    @property
    def doc_no(self) -> Locator:
        return self.part("doc-no")

    @property
    def status_chip(self) -> Locator:
        """The chip carries the status code in data-status; its text is the translated name."""
        return self.part("status-chip").locator("[data-status]")

    def expect_status(self, code: str) -> None:
        expect(self.status_chip).to_have_attribute("data-status", code)

    def total(self, row: str) -> Locator:
        """The amount of a totals panel row `{screen}-totals-{row}` (subtotal, tax, total, or a screen's own row)."""
        return self.part(f"totals-{row}").locator("b").first

    def expect_total(self, row: str, shown: str) -> None:
        expect(self.total(row)).to_have_text(shown)

    def expect_total_danger(self, row: str, danger: bool = True) -> None:
        locator = self.part(f"totals-{row}")
        if danger:
            expect(locator).to_have_class(DANGER_CLASS)
        else:
            expect(locator).not_to_have_class(DANGER_CLASS)

    @property
    def lines(self) -> QuroGrid:
        return QuroGrid(self.part("line"))

    def line_command(self, command: str) -> Locator:
        """A row command button `{screen}-line-{command}`: add-row, mark-delete, restore-row, import-…"""
        return self.part(f"line-{command}")

    @property
    def lines_hint(self) -> Locator:
        return self.pane.locator(".quro-entry-lines-head .quro-hint")

    def expect_enabled(self, *buttons: Locator) -> None:
        for button in buttons:
            expect(button).to_be_visible()
            expect(button).to_be_enabled()

    def expect_disabled(self, *buttons: Locator) -> None:
        """A button the status blocks stays drawn and is disabled (entry-frame.md: never hidden)."""
        for button in buttons:
            expect(button).to_be_visible()
            expect(button).to_be_disabled()

    # Unsaved changes: the screen tab carries data-dirty (app-shell.md 3.3)

    @property
    def tab(self) -> Locator:
        return self.page.get_by_test_id(f"shell-tab-{self.menu}")

    def expect_dirty(self, dirty: bool = True) -> None:
        if dirty:
            expect(self.tab).to_have_attribute("data-dirty", "true")
        else:
            expect(self.tab).not_to_have_attribute("data-dirty", "true")

    # Clicks the circuit may lose

    def click_until(self, button: Locator, shown: Locator) -> None:
        """Clicks until `shown` is visible: the tab is prerendered, so a click before the Blazor circuit connects is
        lost (at most SEARCH_ATTEMPTS tries, as SinglePage.search)."""
        for attempt in range(1, SEARCH_ATTEMPTS + 1):
            button.click()
            try:
                expect(shown.first).to_be_visible(timeout=SEARCH_ATTEMPT_TIMEOUT_MS)
                return
            except AssertionError:
                if attempt == SEARCH_ATTEMPTS:
                    raise

    def add_row(self) -> Locator:
        """The row command Add row until the grid has one more row; returns the new last row."""
        before = self.lines.rows.count()
        self.click_until(self.line_command("add-row"), self.lines.rows.nth(before))
        return self.lines.rows.last

    def field_input(self, test_id: str) -> Locator:
        """The input of a header field: a data set text box carries the test ID on its field element, not the input."""
        element = self.element(test_id)
        return element.locator("input, textarea").first

    # Opening an SM screen and its documents

    def open(self) -> SingleMultiPage:
        super().open()
        return self

    def attached(self) -> SingleMultiPage:
        """The screen's tab was opened by a link (document number link, home step): it is active and drawn."""
        expect(self.tab).to_have_attribute("aria-selected", "true")
        expect(self.screen).to_be_visible()
        expect(self.part("toolbar")).to_be_visible()
        return self

    def new(self) -> SingleMultiPage:
        super().new()
        return self

    def shortcut(self, keys: str) -> None:
        """Keyboard shortcuts (F3, Ctrl+S) are bound on the frame: the focus goes into the title bar first."""
        self.part("title").click()
        self.page.keyboard.press(keys)

    @property
    def find_dialog(self) -> LookupDialog:
        return LookupDialog(self.pane, self.tid("find"))

    def find(self, keyword: str | None = None, **filters: str) -> QuroGrid:
        """The find dialog is open: fills the filters (test ID suffix -> value) and the keyword, then searches."""
        for suffix, value in filters.items():
            self.pane.get_by_test_id(self.tid(f"find-{suffix.replace('_', '-')}")).fill(value)
        return self.find_dialog.search(keyword)

    def open_document(self, number: str, number_field: str) -> SingleMultiPage:
        """Command bar Search -> the find dialog by number -> Select: the document is shown."""
        self.click_until(self.toolbar_button("search"), self.find_dialog.root)
        self.find(number)
        self.find_dialog.pick(number_field, number)
        expect(self.doc_no).to_have_text(number)
        return self

    def pick_partner(self, lookup: str, name_part: str, name: str, name_field: str = "c0") -> None:
        """Header lookup button `{screen}-header-{lookup}-lookup` -> search by a part of the name -> Select."""
        dialog = LookupDialog(self.pane, self.tid(f"{lookup}-lookup"))
        self.click_until(self.part(f"header-{lookup}-lookup"), dialog.root)
        dialog.search(name_part)
        dialog.pick(name_field, name)
        expect(self.field_input(self.tid(f"header-{lookup}-name"))).to_have_value(name)

    # Saving and questions

    @contextmanager
    def answering(self, yes: bool) -> Iterator[None]:
        """Answers the confirm questions asked inside the block.

        The app asks with the browser confirm today; the app dialog `confirm-dialog` is answered too when it shows
        (tester/docs/architecture.md "검사 방법").
        """

        def answer(dialog: Dialog) -> None:
            if yes:
                dialog.accept()
            else:
                dialog.dismiss()

        self.page.on("dialog", answer)
        try:
            yield
            self.answer_app_confirm(yes)
        finally:
            self.page.remove_listener("dialog", answer)

    def answer_app_confirm(self, yes: bool) -> None:
        app = self.page.get_by_test_id(APP_CONFIRM)
        for _ in range(3):
            try:
                expect(app).to_be_visible(timeout=APP_CONFIRM_WAIT_MS)
            except AssertionError:
                return
            self.page.get_by_test_id(f"{APP_CONFIRM}-{'yes' if yes else 'no'}").click()

    def save(self, number: re.Pattern[str], answer_yes: bool = False) -> str:
        """Ctrl+S; questions are answered (no by default); the saved document number matches `number`."""
        with self.answering(answer_yes):
            self.shortcut("Control+s")
            expect(self.doc_no).to_have_text(number)
        expect(self.pane.locator(f'[data-testid="{self.tid("message")}"][data-level="error"]')).to_have_count(0)
        return self.doc_no.inner_text().strip()
