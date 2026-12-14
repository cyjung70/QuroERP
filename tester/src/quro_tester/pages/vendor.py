"""Vendor master screen (S, under Master Data): only its menu codes and test IDs; the behaviour is SinglePage."""

from __future__ import annotations

from playwright.sync_api import Page

from quro_tester.pages.single import SinglePage


class VendorPage(SinglePage):
    STATE = "vendor-header-state"
    ZIP_CODE = "vendor-header-zip-code"
    BUSINESS_REG_NO = "vendor-header-business-reg-no"

    def __init__(self, page: Page) -> None:
        super().__init__(page, "vendor", module="G1BA", menu="G1BA10")
