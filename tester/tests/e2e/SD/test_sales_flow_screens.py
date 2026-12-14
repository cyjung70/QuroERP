"""SD-TS-021 sales flow screens: the screen items, the calculated display and the buttons by status of the sales order,
shipment, sales invoice and AR receipt screens.

Steps 1-10 run on a US test DB, steps 11-12 on a KR test DB. The calculations and error codes themselves are checked by
the API and unit tests; here only the screen shows them. Screen values are found by data-testid (entry-frame.md 8) and
numbers are compared as the screen shows them (the user's language format, QURO_LANGS first value).

Prerequisite data ("사전 데이터") is made through the API with run_id in every business key: customer C
(SHIP_AND_BILL) and C2 (SHIP_THEN_BILL) with a 10% sales tax code, inventory items I1-I3 with 100 on hand each in
MAIN, and two billed C2 invoices. Each test makes its own records, so the tests run in parallel.
"""

from __future__ import annotations

import datetime as dt
import uuid
from dataclasses import dataclass
from decimal import Decimal
from typing import Any

import pytest
from playwright.sync_api import Page, expect

from quro_tester.api import ApiClient
from quro_tester.config import Settings
from quro_tester.data import (
    SALES_ORDERS,
    ar_open_invoices,
    company_today,
    create_ar_receipt,
    create_customer,
    create_goods_receipt,
    create_item,
    create_order_shipment,
    create_sales_tax_code,
    create_shipment_invoice,
    create_tax_area,
    create_vendor,
    get_sales_order,
    num,
    receipt_line,
    tax_code_id,
    unbilled_shipment_lines,
    unique_key,
    warehouse_id,
)
from quro_tester.data import (
    expect as expect_status,
)
from quro_tester.pages.ar_receipt import ArReceiptPage
from quro_tester.pages.sales_invoice import SalesInvoicePage
from quro_tester.pages.sales_order import SO_NO, SalesOrderPage
from quro_tester.pages.shipment import DN_NO, SH_NO, ShipmentPage
from quro_tester.pages.single import switch_language
from quro_tester.pages.single_multi import EDITOR
from quro_tester.resources import resource_text

pytestmark = [pytest.mark.e2e, pytest.mark.ts("SD-TS-021")]

STATE = "CA"
# The US test DB base currency (a customer without a trade currency trades in it)
BASE_CURRENCY = "USD"
ZIP_CODE = "94105"
TAX_RATE = 10
STOCK = 100
DISCOUNT_RATE = Decimal("-5")
SELECT_PARTNER_FIRST = "Common.SelectPartnerFirst"

TOTAL_SO_SQL = "SELECT tot_so_amt FROM sd_sales_order WHERE so_no = %s"
SHIPMENTS_SQL = "SELECT count(*) FROM sd_shipment WHERE customer_id = %s"
RECEIPTS_SQL = "SELECT count(*) FROM sd_ar_receipt WHERE customer_id = %s"


@dataclass(frozen=True)
class SalesData:
    key: str
    today: dt.date
    tax_id: int
    main_id: int
    c: dict[str, Any]
    c2: dict[str, Any]
    items: dict[str, dict[str, Any]]


def _customer(api: ApiClient, key: str, tax_id: int, billing_flow: str) -> dict[str, Any]:
    """A US customer with an address in the tax area's state (the field policy requires state and ZIP code)."""
    return create_customer(
        api,
        key,
        tax_id,
        billingFlow=billing_flow,
        state=STATE,
        zipCode=ZIP_CODE,
        shipState=STATE,
        shipZipCode=ZIP_CODE,
    )


@pytest.fixture
def sales(api: ApiClient, run_id: str, base_codes: dict[str, list[str]]) -> SalesData:
    """Prerequisite data 1-3: the 10% tax code, customers C and C2, items I1-I3 with 100 each in MAIN."""
    key = unique_key(run_id)
    today = company_today(api)
    area = create_tax_area(api, f"{key}A", STATE, [(dt.date(2000, 1, 1), TAX_RATE)])
    # Tax codes are 10 characters at most: T + 6 random characters
    tax_id = create_sales_tax_code(api, f"T{uuid.uuid4().hex[:6].upper()}", area["id"])
    main_id = warehouse_id(api)
    items = {
        name: create_item(api, f"{key}{name}", base_codes["ITEM_CLASS"][0], "INVENTORY") for name in ("I1", "I2", "I3")
    }
    vendor = create_vendor(api, f"{key}V", tax_code_id(api))
    lines = [receipt_line(item["id"], STOCK, 10, main_id) for item in items.values()]
    expect_status(create_goods_receipt(api, vendor["id"], today, main_id, lines), 201)
    return SalesData(
        key=key,
        today=today,
        tax_id=tax_id,
        main_id=main_id,
        c=_customer(api, f"{key}C", tax_id, "SHIP_AND_BILL"),
        c2=_customer(api, f"{key}D", tax_id, "SHIP_THEN_BILL"),
        items=items,
    )


@pytest.fixture
def discount_code(api: ApiClient) -> str:
    """The discount code of rate -5 (SD-BR-404). Discount rates have no maintenance API and the Seed adds none, so a
    test DB without one cannot enter step 2's discount on the screen."""
    rates = expect_status(api.get(f"{SALES_ORDERS}/discount-rates"), 200)
    found = [rate["dcCd"] for rate in rates if Decimal(str(rate["dcRate"])) == DISCOUNT_RATE]
    if not found:
        pytest.skip("No sales discount code with rate -5 in the test DB (sd_discount_rate has no API or Seed row)")
    return found[0]


@pytest.fixture
def ui(page: Page, settings: Settings) -> Page:
    """The signed-in page in the default language, so the shown numbers and texts are that culture's."""
    switch_language(page, settings.default_lang)
    return page


def _order(api: ApiClient, data: SalesData, customer: dict[str, Any], lines: list[dict[str, Any]]) -> dict[str, Any]:
    """POST a sales order of lines (item, qty, price[, dcCd]) with the 10% tax code; the price level question is no."""
    request = {
        "customerId": customer["id"],
        "soDt": data.today.isoformat(),
        "lines": [
            {
                "itemId": line["item"]["id"],
                "soQty": num(line["qty"]),
                "soPrc": num(line["prc"]),
                "dcCd": line.get("dcCd") or "",
                "taxCodeId": data.tax_id,
            }
            for line in lines
        ],
        "updatePriceLevel": False,
    }
    created = expect_status(api.post(SALES_ORDERS, json=request), 201)
    return get_sales_order(api, created["id"])


def _line_of(order: dict[str, Any], item: dict[str, Any]) -> dict[str, Any]:
    return next(line for line in order["lines"] if line["itemId"] == item["id"])


@pytest.fixture
def c2_billing(api: ApiClient, sales: SalesData) -> dict[str, Any]:
    """Prerequisite data 4: C2 order 1 -> two shipments -> one invoice; order 2 -> one shipment -> one invoice."""
    c2 = sales.c2
    i1, i2 = sales.items["I1"], sales.items["I2"]
    so1 = _order(api, sales, c2, [{"item": i1, "qty": 2, "prc": 400}])
    so2 = _order(api, sales, c2, [{"item": i2, "qty": 2, "prc": 400}])
    ship = [
        expect_status(
            create_order_shipment(api, c2["id"], sales.today, sales.main_id, [(_line_of(so, item), qty)]), 201
        )
        for so, item, qty in ((so1, i1, 1), (so1, i1, 1), (so2, i2, 2))
    ]
    unbilled = unbilled_shipment_lines(api, c2["id"], c2.get("currencyCode") or BASE_CURRENCY)
    first = [line for line in unbilled if line["shipmentId"] in (ship[0]["id"], ship[1]["id"])]
    second = [line for line in unbilled if line["shipmentId"] == ship[2]["id"]]
    assert len(first) == 2, "C2 order 1 shipment lines left to bill"
    assert len(second) == 1, "C2 order 2 shipment line left to bill"
    invoices = [
        expect_status(
            create_shipment_invoice(api, c2["id"], sales.today, [(line, line["unbilledQty"]) for line in lines]), 201
        )
        for lines in (first, second)
    ]
    return {"shipments": ship, "invoices": invoices}


@pytest.mark.country("US")
@pytest.mark.br("SD-BR-003")
def test_sales_order_new_before_customer_disables_lines_with_hint(ui, settings, sales):
    # 1: before a customer, the item column and the import buttons are locked and the hint asks for a partner first
    order = SalesOrderPage(ui).open().new()

    order.expect_disabled(order.line_command(order.IMPORT_QUOTATION), order.line_command(order.IMPORT_CART))
    expect(order.lines_hint).to_have_text(resource_text(SELECT_PARTNER_FIRST, settings.default_lang))
    # The status blocks nothing yet, but a new order has nothing to delete: drawn and disabled, never hidden
    order.expect_disabled(order.toolbar_button("delete"))
    # The item column takes no item without a customer (the grid rule itemCd requires customerId)
    item_cell = order.lines.cell(order.add_row(), order.ITEM)
    item_cell.dblclick()
    editor = item_cell.locator(EDITOR)
    if editor.count() > 0:
        editor.fill(sales.items["I1"]["itemCd"])
        editor.press("Tab")
    expect(item_cell).not_to_have_text(sales.items["I1"]["itemCd"])


@pytest.mark.country("US")
@pytest.mark.br("SD-BR-005")
@pytest.mark.br("SD-BR-034")
def test_sales_order_entry_shows_line_amounts_totals_restore_and_find(ui, db, sales, discount_code):
    c = sales.c
    i1, i2, i3 = (sales.items[name]["itemCd"] for name in ("I1", "I2", "I3"))
    order = SalesOrderPage(ui).open().new()

    # 2: customer C by a part of the name, three lines, I3 marked for delete, Ctrl+S
    order.pick_partner("customer", sales.key, c["cName"])
    order.add_line(i1, "10", "1250")
    order.add_line(i2, "5", "280.5", discount_code)
    order.add_line(i3, "20", "45")
    lines = order.lines
    lines.select(lines.row(order.ITEM, i3), order.ITEM_NAME)
    order.line_command("mark-delete").click()

    expect(lines.cell(lines.row(order.ITEM, i1), order.AMOUNT)).to_have_text("12,500.00")
    expect(lines.cell(lines.row(order.ITEM, i2), order.AMOUNT)).to_have_text("1,332.38")
    order.expect_total("subtotal", "13,832.38")
    order.expect_total("tax", "1,383.24")
    order.expect_total("total", "15,215.62")

    so_no = order.save(SO_NO)
    order.expect_status("SO")
    # The marked line was not saved: two lines are left
    expect(lines.rows).to_have_count(2)
    with db.cursor() as cur:
        cur.execute(TOTAL_SO_SQL, (so_no,))
        assert cur.fetchone() == (Decimal("15215.62"),)

    # 3: header remarks and the I1 qty change; restoring the I1 line brings back only that line
    remarks = f"{sales.key} REMARKS"
    order.element(order.REMARKS).fill(remarks)
    order.element(order.REMARKS).press("Tab")
    lines.edit(lines.row(order.ITEM, i1), order.QTY, "12")
    expect(lines.cell(lines.row(order.ITEM, i1), order.AMOUNT)).to_have_text("15,000.00")
    lines.select(lines.row(order.ITEM, i1), order.ITEM_NAME)
    order.line_command("restore-row").click()

    expect(lines.cell(lines.row(order.ITEM, i1), order.QTY)).to_have_text("10.00")
    expect(lines.cell(lines.row(order.ITEM, i1), order.AMOUNT)).to_have_text("12,500.00")
    expect(order.element(order.REMARKS)).to_have_value(remarks)
    order.expect_dirty()

    # 4: Search (F3) asks about the unsaved change -> yes; the find dialog finds the order by number and by customer
    with order.answering(yes=True):
        order.shortcut("F3")
        expect(order.find_dialog.root).to_be_visible()
    found = order.find(so_no)
    expect(found.row(order.FIND_NO, so_no)).to_have_count(1)
    found = order.find(None, customer=sales.key)
    expect(found.row(order.FIND_NO, so_no)).to_have_count(1)
    order.find_dialog.pick(order.FIND_NO, so_no)

    expect(order.doc_no).to_have_text(so_no)
    expect(order.element(order.REMARKS)).not_to_have_value(remarks)
    order.expect_dirty(False)


@pytest.mark.country("US")
@pytest.mark.br("SD-BR-003")
@pytest.mark.br("SD-BR-012")
@pytest.mark.br("SD-BR-104")
@pytest.mark.br("SD-BR-166")
@pytest.mark.br("SD-BR-167")
def test_shipment_invoice_and_order_buttons_follow_status(ui, api, db, sales):
    c, i1, i2 = sales.c, sales.items["I1"], sales.items["I2"]
    # The order of step 2, made through the API (the screen entry is step 2's test); the discount is not needed here
    so = _order(api, sales, c, [{"item": i1, "qty": 10, "prc": 1250}, {"item": i2, "qty": 5, "prc": "280.5"}])

    # 5: a new shipment of C imports all of the I1 order line; the save makes the invoice (SHIP_AND_BILL)
    shipment = ShipmentPage(ui).open().new()
    shipment.pick_partner("customer", sales.key, c["cName"])
    shipment.import_order_lines(so["soNo"], [i1["itemCd"]])
    shipment.save(SH_NO)
    shipment.expect_status("BL")
    expect(shipment.invoice_no).to_have_text(DN_NO)
    dn_no = shipment.invoice_no.inner_text().strip()
    with db.cursor() as cur:
        cur.execute(SHIPMENTS_SQL, (c["id"],))
        assert cur.fetchone() == (1,)

    # 6: the invoice number opens the sales invoice screen with that invoice
    shipment.invoice_no.click()
    invoice = SalesInvoicePage(ui).attached()
    expect(invoice.doc_no).to_have_text(dn_no)
    invoice.expect_status("OP")
    invoice.expect_enabled(invoice.toolbar_button("apply-credit"))

    # 7: the order is released (RE): save, row edit and delete are drawn and disabled
    order = SalesOrderPage(ui).open().open_order(so["soNo"])
    order.expect_status("RE")
    order.expect_disabled(
        order.toolbar_button("save"),
        order.line_command("add-row"),
        order.line_command("mark-delete"),
        order.toolbar_button("delete"),
    )

    # 8: 100.00 received on the invoice; the invoice shows PA, save, delete and Void disabled, Apply Credit enabled
    open_invoices = ar_open_invoices(api, c["id"])
    invoice_id = next(row["salesInvoiceId"] for row in open_invoices if row["dnNo"] == dn_no)
    expect_status(create_ar_receipt(api, c["id"], sales.today, 100, [(invoice_id, 100, 0)]), 201)
    invoice = SalesInvoicePage(ui).open().open_invoice(dn_no)
    invoice.expect_status("PA")
    invoice.expect_disabled(
        invoice.toolbar_button("save"), invoice.toolbar_button("delete"), invoice.toolbar_button("void")
    )
    invoice.expect_enabled(invoice.toolbar_button("apply-credit"))


@pytest.mark.country("US")
@pytest.mark.br("SD-BR-708")
def test_receipt_unapplied_amount_turns_danger_and_blocks_save(ui, db, sales, c2_billing):
    c2 = sales.c2
    first, second = (invoice["dnNo"] for invoice in c2_billing["invoices"])

    # 9: C2, the two invoices, 1,000.00 received; 600 + 300 leaves 100.00, 700 + 400 is 100.00 over in danger
    receipt = ArReceiptPage(ui).open().new()
    receipt.pick_partner("customer", sales.key, c2["cName"])
    receipt.import_invoice(first)
    receipt.import_invoice(second)
    receipt.receive("1000")
    receipt.apply(first, "600")
    receipt.apply(second, "300")
    receipt.expect_total("unapplied", "100.00")
    receipt.expect_total_danger("unapplied", False)

    receipt.apply(first, "700")
    receipt.apply(second, "400")
    receipt.expect_total("unapplied", "-100.00")
    receipt.expect_total_danger("unapplied")
    # Save stays enabled on a new receipt; the save is refused with SD-E-708 and the receipt stays new
    receipt.expect_enabled(receipt.toolbar_button("save"))
    with receipt.answering(False):
        receipt.shortcut("Control+s")
    expect(receipt.pane.locator(f'[data-testid="{receipt.tid("message")}"][data-level="error"]')).to_be_visible()
    with db.cursor() as cur:
        cur.execute(RECEIPTS_SQL, (c2["id"],))
        assert cur.fetchone() == (0,)


@pytest.mark.country("US")
@pytest.mark.br("SD-BR-166")
@pytest.mark.br("SD-BR-168")
def test_billed_shipment_locks_billed_line_and_void(ui, sales, c2_billing):
    billed = c2_billing["shipments"][0]

    # 10: the billed C2 shipment: BL, its billed line cannot be marked for delete, Void is disabled
    shipment = ShipmentPage(ui).open().open_shipment(billed["shipNo"])
    shipment.expect_status("BL")
    lines = shipment.lines
    lines.select(lines.row(shipment.ITEM, sales.items["I1"]["itemCd"]), shipment.ITEM_NAME)
    shipment.expect_disabled(shipment.line_command("mark-delete"), shipment.toolbar_button("void"))


@pytest.mark.country("KR")
@pytest.mark.br("SD-BR-003")
def test_kr_sales_order_ship_to_has_no_state_and_country_kr(ui):
    # 11: the ship-to area of a new KR order has no State field and defaults the country to KR
    order = SalesOrderPage(ui).open().new()
    order.element(f"{order.SHIP_TO}-toggle").click()
    expect(order.element(f"{order.SHIP_TO}-toggle")).to_have_attribute("aria-expanded", "true")

    order.expect_absent(order.SHIP_STATE)
    expect(order.field_input(order.SHIP_COUNTRY)).to_have_value("KR")


@pytest.mark.country("KR")
@pytest.mark.br("SD-BR-104")
def test_kr_sales_invoice_header_has_no_exemption_certificate(ui):
    # 12: a new KR invoice has no exemption certificate number field
    invoice = SalesInvoicePage(ui).open().new()

    invoice.expect_shown(f"{invoice.test_id}-header")
    invoice.expect_absent(invoice.TAX_EXEMPTION_CERT_NO)
