"""Sales order screen (SD-UC-002, SM): only its menu codes and test IDs; the behaviour is SingleMultiPage."""

from __future__ import annotations

import re

from playwright.sync_api import Page

from quro_tester.pages.single_multi import SingleMultiPage

# SO + yymm + 6 digits (the screen shows the number the API gave)
SO_NO = re.compile(r"^SO\d{4}\d{6}$")


class SalesOrderPage(SingleMultiPage):
    REMARKS = "sales-order-header-remarks"
    SHIP_TO = "sales-order-header-ship-to"
    SHIP_STATE = "sales-order-header-ship-state"
    SHIP_COUNTRY = "sales-order-header-ship-country"
    IMPORT_QUOTATION = "import-quotation"
    IMPORT_CART = "import-cart"
    # Line grid fields (sd.sales-order.entry)
    ITEM = "itemCd"
    ITEM_NAME = "itemName"
    QTY = "soQty"
    PRICE = "soPrc"
    DISCOUNT = "dcCd"
    AMOUNT = "soAmt"
    # Find dialog list: the first column is the SO number
    FIND_NO = "c0"

    def __init__(self, page: Page) -> None:
        super().__init__(page, "sales-order", module="G3SD", menu="G3SD02")

    def open(self) -> SalesOrderPage:
        super().open()
        return self

    def new(self) -> SalesOrderPage:
        super().new()
        return self

    def open_order(self, so_no: str) -> SalesOrderPage:
        self.open_document(so_no, self.FIND_NO)
        return self

    def add_line(self, item_cd: str, qty: str, price: str, discount: str | None = None) -> None:
        """Add Row, then the item code, qty, price and discount code cells of the new last line."""
        self.line_command("add-row").click()
        new_row = self.lines.rows.last
        self.lines.edit(new_row, self.ITEM, item_cd)
        row = self.lines.row(self.ITEM, item_cd)
        self.lines.edit(row, self.QTY, qty)
        self.lines.edit(row, self.PRICE, price)
        if discount is not None:
            self.lines.edit(row, self.DISCOUNT, discount)
