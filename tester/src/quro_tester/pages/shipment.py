"""Shipment screen (SD-UC-051, SM): its menu codes, test IDs and the order line import dialog."""

from __future__ import annotations

import re

from playwright.sync_api import Locator, Page, expect

from quro_tester.pages.single_multi import SingleMultiPage, exact

# Shipment number SH + 7 digits; the invoice the SHIP_AND_BILL save made: DN + 7 digits
SH_NO = re.compile(r"^SH\d{7}$")
DN_NO = re.compile(r"^DN\d{7}$")


class ShipmentPage(SingleMultiPage):
    INVOICE_NO = "shipment-header-sales-invoice-no"
    ORDER_IMPORT = "shipment-order-import"
    ITEM = "itemCd"
    ITEM_NAME = "itemName"
    FIND_NO = "c0"

    def __init__(self, page: Page) -> None:
        super().__init__(page, "shipment", module="G3SD", menu="G3SD03")

    def open(self) -> ShipmentPage:
        super().open()
        return self

    def new(self) -> ShipmentPage:
        super().new()
        return self

    def open_shipment(self, ship_no: str) -> ShipmentPage:
        self.open_document(ship_no, self.FIND_NO)
        return self

    @property
    def invoice_no(self) -> Locator:
        return self.pane.get_by_test_id(self.INVOICE_NO)

    def import_order_lines(self, so_no: str, item_cds: list[str]) -> None:
        """Import Order -> the order's open lines -> check the items' lines (qty as offered: all) -> Import."""
        self.line_command("import-order").click()
        dialog = self.pane.get_by_test_id(self.ORDER_IMPORT)
        expect(dialog).to_be_visible()
        self.pane.get_by_test_id(f"{self.ORDER_IMPORT}-keyword").fill(so_no)
        self.pane.get_by_test_id(f"{self.ORDER_IMPORT}-search").click()
        rows = self.pane.get_by_test_id(f"{self.ORDER_IMPORT}-row")
        expect(rows.first).to_be_visible()
        for item_cd in item_cds:
            row = rows.filter(has=self.page.locator("td", has_text=exact(item_cd)))
            expect(row).to_have_count(1)
            row.locator("input[type=checkbox]").check()
        self.pane.get_by_test_id(f"{self.ORDER_IMPORT}-import").click()
        expect(dialog).to_have_count(0)
