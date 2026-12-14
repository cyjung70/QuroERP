"""AR receipt screen (SD-UC-029, SM): its menu codes, test IDs and the invoice import dialog."""

from __future__ import annotations

from playwright.sync_api import Page

from quro_tester.pages.single_multi import LookupDialog, SingleMultiPage


class ArReceiptPage(SingleMultiPage):
    RECEIVE_AMT = "ar-receipt-header-receive-amt"
    INVOICE_LOOKUP = "ar-receipt-invoice-lookup"
    # Line grid fields (sd.ar-receipt.entry)
    DN_NO = "dnNo"
    APPLIED = "clsAmt"
    # Invoice import list: the first column is the invoice number
    LOOKUP_DN_NO = "c0"

    def __init__(self, page: Page) -> None:
        super().__init__(page, "ar-receipt", module="G3SD", menu="G3SD07")

    def open(self) -> ArReceiptPage:
        super().open()
        return self

    def new(self) -> ArReceiptPage:
        super().new()
        return self

    def receive(self, amount: str) -> None:
        box = self.pane.get_by_test_id(self.RECEIVE_AMT)
        box.fill(amount)
        box.press("Tab")

    def import_invoice(self, dn_no: str) -> None:
        """Import Invoices adds one picked open invoice at a time (SD-BR-711)."""
        self.line_command("import-invoices").click()
        dialog = LookupDialog(self.pane, self.INVOICE_LOOKUP)
        dialog.search(dn_no)
        dialog.pick(self.LOOKUP_DN_NO, dn_no)

    def apply(self, dn_no: str, amount: str) -> None:
        self.lines.edit(self.lines.row(self.DN_NO, dn_no), self.APPLIED, amount)
