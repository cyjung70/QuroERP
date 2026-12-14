"""Customer master screen (SD-UC-001, S): only its menu codes and test IDs; the behaviour is SinglePage."""

from __future__ import annotations

from playwright.sync_api import Page

from quro_tester.pages.single import SinglePage


class CustomerPage(SinglePage):
    SEARCH_NAME = "customer-search-c-name"
    STATE = "customer-header-state"
    ZIP_CODE = "customer-header-zip-code"
    BUSINESS_REG_NO = "customer-header-business-reg-no"
    # The certificate section is drawn under the form for a loaded customer only (BC-BR-524)
    TAX_EXEMPTIONS = "customer-tax-exemptions"

    def __init__(self, page: Page) -> None:
        super().__init__(page, "customer", module="G3SD", menu="G3SD01")

    def find(self, c_name: str) -> CustomerPage:
        self.search(self.SEARCH_NAME, c_name)
        return self
