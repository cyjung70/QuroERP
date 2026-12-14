"""Sales invoice screen (SD-UC-003, SM): only its menu codes and test IDs; the behaviour is SingleMultiPage."""

from __future__ import annotations

from playwright.sync_api import Page

from quro_tester.pages.single_multi import SingleMultiPage


class SalesInvoicePage(SingleMultiPage):
    TAX_EXEMPTION_CERT_NO = "sales-invoice-header-tax-exemption-cert-no"
    FIND_NO = "c0"

    def __init__(self, page: Page) -> None:
        super().__init__(page, "sales-invoice", module="G3SD", menu="G3SD04")

    def open(self) -> SalesInvoicePage:
        super().open()
        return self

    def new(self) -> SalesInvoicePage:
        super().new()
        return self

    def attached(self) -> SalesInvoicePage:
        super().attached()
        return self

    def open_invoice(self, dn_no: str) -> SalesInvoicePage:
        self.open_document(dn_no, self.FIND_NO)
        return self
