"""Test data made through the API (tester/docs/architecture.md "폴더": data.py).

Every helper asserts the expected status and returns the response body. Numbers come back as Decimal, so amounts and
quantities are compared exactly. Business keys carry the run ID plus a short random part: xdist workers share the
run ID.
"""

from __future__ import annotations

import datetime as dt
import json
import uuid
from decimal import Decimal
from typing import Any
from zoneinfo import ZoneInfo

import httpx

from quro_tester.api import ApiClient, problem_code

LOCALIZATION = "/api/bc/localization"
TAX_CODES = "/api/bc/tax-codes"
ITEMS = "/api/bc/items"
WAREHOUSE_OPTIONS = "/api/mm/warehouses/options"
INVENTORY_SETTING = "/api/mm/inventory-setting"
VENDORS = "/api/mm/vendors"
PURCHASE_ORDERS = "/api/mm/purchase-orders"
GOODS_RECEIPTS = "/api/mm/goods-receipts"
UNPLANNED_RECEIPTS = "/api/mm/unplanned-receipts"
CODES = "/api/bc/codes"
OPEN_PO_LINES = "/api/mm/goods-receipts/open-po-lines"
SUPPLIER_INVOICES = "/api/mm/supplier-invoices"
OPEN_RECEIPT_LINES = "/api/mm/supplier-invoices/open-receipt-lines"
AP_PAYMENTS = "/api/mm/ap-payments"
AP_OPEN_INVOICES = "/api/mm/ap-payments/open-invoices"
VENDOR_RETURNS = "/api/mm/vendor-returns"
INVENTORY_STATEMENT_DETAIL = "/api/mm/reports/inventory-statement-detail"
CUSTOMERS = "/api/sd/customers"
SHIPMENTS = "/api/sd/shipments"
SET_ITEMS = "/api/bc/set-items"
SALES_ORDERS = "/api/sd/sales-orders"
SALES_INVOICES = "/api/sd/sales-invoices"
AR_RECEIPTS = "/api/sd/ar-receipts"
AR_OPEN_INVOICES = "/api/sd/ar-receipts/open-invoices"
CREDIT_MEMOS = "/api/sd/credit-memos"
INVENTORY_CLOSING = "/api/mm/inventory-closing"
COST_ADJUSTMENTS = "/api/mm/cost-adjustments"
LOCALIZATION_SETTING = "/api/bc/localization-setting"
CURRENCIES = "/api/bc/currencies"
EXCHANGE_RATES = "/api/bc/exchange-rates"
TAX_AREAS = "/api/bc/tax-areas"
BUSINESS_PLACES = "/api/bc/business-places"
COMPANY = "/api/bc/company"
UNBILLED_SHIPMENT_LINES = "/api/sd/shipments/unbilled-lines"

DEFAULT_WAREHOUSE = "MAIN"
NO_TAX = "NONE"

# Required partner fields of create_vendor and create_customer (fictitious values)
PARTNER_PHONE = "555-0100"
PARTNER_ZIP_CODE = "10001"
PARTNER_STATE = "NY"
KR_TAX_PARTY_TYPE = "INDIVIDUAL"

# Business data codes the Seed leaves without Minor codes (architecture.md "Fixture": base_codes)
SALES_REP = "SALES_REP"
BASE_CODE_MAJORS = ("ITEM_CLASS", SALES_REP, "GRADE", "OFFSET", "DISCOUNT_STATUS")
BASE_CODE_VALUES = (("TST1", "테스트 1", "Test 1"), ("TST2", "테스트 2", "Test 2"))

# The fields of an item update request (UpdateItemRequest): the update replaces them all, so they are sent as read
ITEM_FIELDS = (
    "itemName",
    "itemName2",
    "itemDesc",
    "itemType",
    "unit",
    "itemClass",
    "validFlag",
    "usdPrc",
    "soUsdPrc",
    "upcCode",
    "location",
    "reorderPoint",
    "memo1",
    "memo2",
    "memo3",
    "memo4",
    "memo5",
    "itemGrade",
    "taxable",
    "vatKind",
    "lotManaged",
    "locationManaged",
    "showComponents",
)


def body(response: httpx.Response) -> Any:
    """The JSON body with numbers as Decimal (no float rounding)."""
    return json.loads(response.text, parse_float=Decimal)


def describe(response: httpx.Response) -> str:
    request = response.request
    return f"{request.method} {request.url.path} -> {response.status_code} {problem_code(response) or ''}".strip()


def expect(response: httpx.Response, status: int) -> Any:
    assert response.status_code == status, describe(response)
    return body(response) if response.content else None


def expect_problem(response: httpx.Response, status: int, code: str) -> dict[str, Any]:
    """Status + Problem Details code (tester/AGENTS.md §5.4). The API sends code and args, the screen the message."""
    assert response.status_code == status, describe(response)
    problem = body(response)
    assert problem["code"] == code, describe(response)
    return problem


def unique_key(run_id: str) -> str:
    """run_id (9 characters) + 6 random hex characters: unique across xdist workers, fits the 18-character item code."""
    return f"{run_id}{uuid.uuid4().hex[:6].upper()}"


def company_today(api: ApiClient) -> dt.date:
    """Today in the company time zone: the date the server gives new documents and stock movements."""
    zone = expect(api.get(LOCALIZATION), 200)["timeZone"]
    return dt.datetime.now(ZoneInfo(zone)).date()


def tax_code_id(api: ApiClient, code: str = NO_TAX) -> int:
    rows = expect(api.get(TAX_CODES), 200)
    found = [row["id"] for row in rows if row["taxCode"] == code]
    assert found, f"Tax code {code} is not in the test DB"
    return found[0]


def warehouse_id(api: ApiClient, code: str = DEFAULT_WAREHOUSE) -> int:
    rows = expect(api.get(WAREHOUSE_OPTIONS), 200)
    found = [row["id"] for row in rows if row["warehouseCode"] == code]
    assert found, f"Warehouse {code} is not in the test DB"
    return found[0]


def company_country(api: ApiClient) -> str:
    """The country of the client's company (US or KR), which picks the country pack (BC-BR-430)."""
    return expect(api.get(LOCALIZATION), 200)["countryCode"]


def _partner_fields(api: ApiClient) -> dict[str, Any]:
    """The fields every new vendor and customer needs in the company's country.

    The domain requires phone 1 and zip code (MM-BR-851, SD-BR-301). The country pack makes state and zip code
    REQUIRED in US and hides state in KR (field-policy.md "1차 국가팩 값", BC-BR-432); a KR partner needs its tax party
    type (MM-BR-872, SD-BR-332). The zip code has 5 digits, so it also fits the KR form.
    """
    fields: dict[str, Any] = {"phone1": PARTNER_PHONE, "zipCode": PARTNER_ZIP_CODE}
    if company_country(api) == "KR":
        fields["taxPartyType"] = KR_TAX_PARTY_TYPE
    else:
        fields["state"] = PARTNER_STATE
    return fields


def create_vendor(api: ApiClient, key: str, tax_id: int, **fields: Any) -> dict[str, Any]:
    """A vendor with the required fields of the company's country; fields adds or overrides request values."""
    request: dict[str, Any] = {"vName": f"{key} VENDOR", "taxCodeId": tax_id, **_partner_fields(api)}
    request.update(fields)
    return expect(api.post(VENDORS, json=request), 201)


def create_customer(api: ApiClient, key: str, tax_id: int, **fields: Any) -> dict[str, Any]:
    """A customer with the required fields of the company's country; fields adds or overrides request values, e.g.
    billingFlow="SHIP_AND_BILL".

    Besides the vendor fields a customer needs a ship-to name and a sales rep (SD-BR-301); the rep is a base code
    (ensure_base_codes), read only when the caller gives none. The ship-to zip code is optional on the customer but
    required on its orders and invoices, which copy it (sales-order.md, sales-invoice.md "입력 내용"), so it is filled.
    """
    request: dict[str, Any] = {
        "cName": f"{key} CUSTOMER",
        "shipName": f"{key} SHIP TO",
        "shipZipCode": PARTNER_ZIP_CODE,
        "taxCodeId": tax_id,
    }
    request.update(_partner_fields(api))
    if "rep" not in fields:
        request["rep"] = ensure_base_codes(api, (SALES_REP,))[SALES_REP][0]
    request.update(fields)
    return expect(api.post(CUSTOMERS, json=request), 201)


def create_stock_item(
    api: ApiClient, key: str, item_class: str, item_type: str = "INVENTORY", lot_managed: bool | None = None
) -> dict[str, Any]:
    """An item with its own stock (INVENTORY or SET), taxable (country-neutral, architecture.md "국가"), no stock yet.

    lot_managed True keeps its stock per Lot (MM-BR-351, MM-BR-834).
    """
    return create_item(api, key, item_class, item_type, lot_managed)


def create_item(
    api: ApiClient, key: str, item_class: str, item_type: str, lot_managed: bool | None = None, **fields: Any
) -> dict[str, Any]:
    """A taxable item of the type (INVENTORY, SERVICE, KIT, SET) with the key as item code (18 characters at most).

    fields adds request values, e.g. reorderPoint=110.
    """
    request: dict[str, Any] = {
        "itemCd": key,
        "itemName": f"{key} ITEM",
        "itemType": item_type,
        "itemClass": item_class,
        "taxable": True,
    }
    if lot_managed is not None:
        request["lotManaged"] = lot_managed
    request.update(fields)
    return expect(api.post(ITEMS, json=request), 201)


def get_item(api: ApiClient, item_id: int) -> dict[str, Any]:
    return expect(api.get(f"{ITEMS}/{item_id}"), 200)


def create_purchase_order(
    api: ApiClient, vendor_id: int, po_dt: dt.date, lines: list[tuple[int, int | str | Decimal, int | str | Decimal]]
) -> httpx.Response:
    """POST a purchase order. Lines are (item ID, qty, price). The vendor price question is answered no (MM-BR-016)."""
    request = {
        "vendorId": vendor_id,
        "poDt": po_dt.isoformat(),
        "lines": [{"itemId": item, "poQty": num(qty), "poPrc": num(prc), "dcRate": 0} for item, qty, prc in lines],
        "updateVendorPrice": False,
    }
    return api.post(PURCHASE_ORDERS, json=request)


def approve_purchase_order(api: ApiClient, po: dict[str, Any]) -> httpx.Response:
    return api.post(f"{PURCHASE_ORDERS}/{po['id']}/approve", json={"updatedAt": po["updatedAt"]})


def approved_purchase_order(
    api: ApiClient, vendor_id: int, po_dt: dt.date, item_id: int, qty: int | str | Decimal, prc: int | str | Decimal
) -> dict[str, Any]:
    """A one-line purchase order, approved (status PO, MM-BR-024)."""
    po = expect(create_purchase_order(api, vendor_id, po_dt, [(item_id, qty, prc)]), 201)
    return expect(approve_purchase_order(api, po), 200)


def get_purchase_order(api: ApiClient, po_id: int) -> dict[str, Any]:
    return expect(api.get(f"{PURCHASE_ORDERS}/{po_id}"), 200)


def po_update_request(po: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read purchase order, every line unchanged, then the given header changes."""
    request = {
        "vendorId": po["vendorId"],
        "poDt": po["poDt"],
        "currencyCode": po["currencyCode"],
        "exchangeRate": num(po["exchangeRate"]),
        "incoterms": po["incoterms"],
        "dueDt": po["dueDt"],
        "warehouseId": po["warehouseId"],
        "paymentTerms": po["paymentTerms"],
        "buyer": po["buyer"],
        "remarks": po["remarks"],
        "lines": [
            {
                "id": line["id"],
                "itemId": line["itemId"],
                "itemName": line["itemName"],
                "poQty": num(line["poQty"]),
                "poPrc": num(line["poPrc"]),
                "dcRate": num(line["dcRate"]),
                "dueDt": line["dueDt"],
                "warehouseId": line["warehouseId"],
                "taxCodeId": line["taxCodeId"],
            }
            for line in po["lines"]
        ],
        "updatedAt": po["updatedAt"],
        "updateVendorPrice": False,
    }
    request.update(changes)
    return request


def receipt_line(
    item_id: int, qty: int | str | Decimal, prc: int | str | Decimal, warehouse: int, po_line_id: int | None = None
) -> dict[str, Any]:
    """A new receipt line: from a PO line when po_line_id is given, else an item entered directly (MM-BR-114)."""
    return {
        "itemId": item_id,
        "warehouseId": warehouse,
        "grQty": num(qty),
        "grPrc": num(prc),
        "purchaseOrderLineId": po_line_id,
    }


def create_goods_receipt(
    api: ApiClient,
    vendor_id: int,
    gr_dt: dt.date,
    warehouse: int,
    lines: list[dict[str, Any]],
    confirm_over_receipt: bool | None = None,
) -> httpx.Response:
    request: dict[str, Any] = {
        "vendorId": vendor_id,
        "grDt": gr_dt.isoformat(),
        "warehouseId": warehouse,
        "lines": lines,
    }
    if confirm_over_receipt is not None:
        request["confirmOverReceipt"] = confirm_over_receipt
    return api.post(GOODS_RECEIPTS, json=request)


def get_goods_receipt(api: ApiClient, gr_id: int) -> dict[str, Any]:
    return expect(api.get(f"{GOODS_RECEIPTS}/{gr_id}"), 200)


def gr_update_request(gr: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read goods receipt, every saved line unchanged (MM-BR-107), then the given header changes."""
    request = {
        "vendorId": gr["vendorId"],
        "grDt": gr["grDt"],
        "warehouseId": gr["warehouseId"],
        "refNo": gr["refNo"],
        "remarks": gr["remarks"],
        "currencyCode": gr["currencyCode"],
        "exchangeRate": num(gr["exchangeRate"]),
        "lines": [
            {
                "id": line["id"],
                "itemId": line["itemId"],
                "itemName": line["itemName"],
                "warehouseId": line["warehouseId"],
                "grQty": num(line["grQty"]),
                "grPrc": num(line["grPrc"]),
                "taxCodeId": line["taxCodeId"],
                "deductible": line["deductible"],
                "purchaseOrderLineId": line["purchaseOrderLineId"],
                "locationId": line["locationId"],
                "supplierLotNo": line["supplierLotNo"],
                "mfgDt": line["mfgDt"],
                "expiryDt": line["expiryDt"],
                "palletQty": None if line["palletQty"] is None else num(line["palletQty"]),
            }
            for line in gr["lines"]
        ],
        "updatedAt": gr["updatedAt"],
    }
    request.update(changes)
    return request


def delete_goods_receipt(api: ApiClient, gr: dict[str, Any]) -> httpx.Response:
    return api.delete(f"{GOODS_RECEIPTS}/{gr['id']}", params={"updatedAt": gr["updatedAt"]})


def code_in_use(api: ApiClient, major: str) -> str:
    """The first Minor code in use under a Major the Seed fills (for example DEPARTMENT)."""
    rows = expect(api.get(CODES, params={"majorCode": major}), 200)
    found = [row["minorCode"] for row in rows if row["useYn"]]
    assert found, f"No {major} code in use in the test DB"
    return found[0]


def ensure_base_codes(api: ApiClient, majors: tuple[str, ...] = BASE_CODE_MAJORS) -> dict[str, list[str]]:
    """Business data codes of the client's company with at least two in use (architecture.md "Fixture": base_codes).

    TST1 and TST2 are added through PUT /api/bc/codes when a Major has fewer than two in use. majors limits the check to
    some of BASE_CODE_MAJORS.
    """
    codes: dict[str, list[str]] = {}
    for major in majors:
        r = api.get(CODES, params={"majorCode": major})
        assert r.status_code == 200, f"GET {CODES}?majorCode={major} -> {r.status_code} {problem_code(r)}"
        rows = r.json()
        in_use = [c["minorCode"] for c in rows if c["useYn"]]
        if len(in_use) < 2:
            existing = {c["minorCode"] for c in rows}
            # The sort order is required, 1 or more, and unique within the Major (SD-BR-913)
            next_order = max((c["sortOrder"] for c in rows), default=0) + 1
            missing = [v for v in BASE_CODE_VALUES if v[0] not in existing]
            inserted = [
                {"minorCode": code, "names": {"ko": ko, "en": en}, "sortOrder": next_order + i, "useYn": True}
                for i, (code, ko, en) in enumerate(missing)
            ]
            saved = api.put(CODES, json={"majorCode": major, "inserted": inserted, "updated": [], "deleted": []})
            # Another xdist worker may have added them first, so a refused save is judged by reading again
            r = saved if saved.status_code == 200 else api.get(CODES, params={"majorCode": major})
            in_use = [c["minorCode"] for c in r.json() if c["useYn"]] if r.status_code == 200 else []
            assert len(in_use) >= 2, f"{major}: PUT {CODES} -> {saved.status_code} {problem_code(saved)}"
        codes[major] = in_use
    return codes


def item_update_request(item: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read item: every field as read (the update replaces them all), then the given changes."""
    request = {field: item.get(field) for field in ITEM_FIELDS}
    # Prices and the reorder point come back as Decimal from expect(), which JSON cannot carry
    request = {field: num(value) if isinstance(value, Decimal) else value for field, value in request.items()}
    request["updatedAt"] = item["updatedAt"]
    request.update(changes)
    return request


def create_unplanned_receipt(
    api: ApiClient,
    ur_dt: dt.date,
    dept: str,
    warehouse: int,
    item_id: int,
    qty: int | str | Decimal,
    amount: int | str | Decimal,
) -> httpx.Response:
    """An unplanned receipt with one line (MM-BR-204). Amount 0 is a free receipt (MM-BR-203)."""
    request = {
        "urDt": ur_dt.isoformat(),
        "dept": dept,
        "requestor": "TESTER",
        "warehouseId": warehouse,
        "lines": [{"itemId": item_id, "urQty": num(qty), "urAmt": num(amount)}],
    }
    return api.post(UNPLANNED_RECEIPTS, json=request)


def delete_unplanned_receipt(api: ApiClient, ur: dict[str, Any]) -> httpx.Response:
    return api.delete(f"{UNPLANNED_RECEIPTS}/{ur['id']}", params={"updatedAt": ur["updatedAt"]})


def open_po_lines(api: ApiClient, vendor_id: int) -> list[dict[str, Any]]:
    return expect(api.get(OPEN_PO_LINES, params={"vendorId": vendor_id}), 200)


def create_direct_shipment(
    api: ApiClient,
    customer_id: int,
    ship_dt: dt.date,
    warehouse: int,
    item_id: int,
    qty: int | str | Decimal,
    prc: int | str | Decimal,
    tax_id: int,
    lot_no: str | None = None,
) -> httpx.Response:
    """A shipment with one line entered directly, without a sales order (SD-BR-173).

    lot_no picks the Lot of a lot-managed item (MM-BR-355); the shipment does not pick it for a line that is not a Kit.
    """
    line: dict[str, Any] = {
        "itemId": item_id,
        "warehouseId": warehouse,
        "shipQty": num(qty),
        "shipPrc": num(prc),
        "taxCodeId": tax_id,
    }
    if lot_no is not None:
        line["lotNo"] = lot_no
    request = {
        "customerId": customer_id,
        "shipDt": ship_dt.isoformat(),
        "warehouseId": warehouse,
        "shipZipCode": PARTNER_ZIP_CODE,
        "lines": [line],
    }
    return api.post(SHIPMENTS, json=request)


def create_supplier_invoice(
    api: ApiClient,
    vendor_id: int,
    invoice_dt: dt.date,
    lines: list[tuple[int, int | str | Decimal, int | str | Decimal]],
    ref_no: str | None = None,
    confirm_price_difference: bool | None = None,
    due_dt: dt.date | None = None,
) -> httpx.Response:
    """A supplier invoice matching receipt lines. Lines are (goods receipt line ID, qty, price).

    ref_no is the vendor's invoice number, required and one per vendor (MM-BR-764): a new random one when left out;
    confirm_price_difference answers MM-W-754 (MM-BR-754); due_dt is the payment due date, the invoice date when
    left out.
    """
    request: dict[str, Any] = {
        "vendorId": vendor_id,
        "refNo": ref_no if ref_no is not None else f"VI{uuid.uuid4().hex[:10].upper()}",
        "invoiceDt": invoice_dt.isoformat(),
        "taxInvoiceReceived": False,
        "lines": [{"goodsReceiptLineId": line, "qty": num(qty), "prc": num(prc)} for line, qty, prc in lines],
    }
    if confirm_price_difference is not None:
        request["confirmPriceDifference"] = confirm_price_difference
    if due_dt is not None:
        request["dueDt"] = due_dt.isoformat()
    return api.post(SUPPLIER_INVOICES, json=request)


def get_supplier_invoice(api: ApiClient, invoice_id: int) -> dict[str, Any]:
    return expect(api.get(f"{SUPPLIER_INVOICES}/{invoice_id}"), 200)


def supplier_invoice_update_request(invoice: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read supplier invoice: every saved line unchanged (MM-BR-760), then the header changes."""
    request: dict[str, Any] = {
        "vendorId": invoice["vendorId"],
        "refNo": invoice["refNo"],
        "invoiceDt": invoice["invoiceDt"],
        "dueDt": invoice["dueDt"],
        "terms": invoice["terms"],
        "exchangeRate": num(invoice["exchangeRate"]),
        "taxInvoiceReceived": invoice["taxInvoiceReceived"],
        "remarks": invoice["remarks"],
        "lines": [
            {
                "id": line["id"],
                "goodsReceiptLineId": line["goodsReceiptLineId"],
                "qty": num(line["qty"]),
                "prc": num(line["prc"]),
                "taxCodeId": line["taxCodeId"],
                "deductible": line["deductible"],
            }
            for line in invoice["lines"]
        ],
        "updatedAt": invoice["updatedAt"],
    }
    request.update(changes)
    return request


def delete_supplier_invoice(api: ApiClient, invoice: dict[str, Any]) -> httpx.Response:
    return api.delete(f"{SUPPLIER_INVOICES}/{invoice['id']}", params={"updatedAt": invoice["updatedAt"]})


def open_receipt_lines(api: ApiClient, vendor_id: int, currency_code: str) -> list[dict[str, Any]]:
    """Receipt lines the supplier invoice can match, in receipt date and number order (MM-BR-763)."""
    params = {"vendorId": vendor_id, "currencyCode": currency_code}
    return expect(api.get(OPEN_RECEIPT_LINES, params=params), 200)


def create_ap_payment(
    api: ApiClient,
    vendor_id: int,
    cls_dt: dt.date,
    pay_method: str,
    pay_amt: int | str | Decimal,
    lines: list[tuple[int, int | str | Decimal]],
) -> httpx.Response:
    """POST an AP payment. Lines are (supplier invoice ID, amount); a Debit Memo's amount is negative (MM-BR-954)."""
    request = {
        "vendorId": vendor_id,
        "clsDt": cls_dt.isoformat(),
        "payMethod": pay_method,
        "payAmt": num(pay_amt),
        "lines": [{"supplierInvoiceId": invoice, "clsAmt": num(amount)} for invoice, amount in lines],
    }
    return api.post(AP_PAYMENTS, json=request)


def get_ap_payment(api: ApiClient, payment_id: int) -> dict[str, Any]:
    return expect(api.get(f"{AP_PAYMENTS}/{payment_id}"), 200)


def delete_ap_payment(api: ApiClient, payment: dict[str, Any]) -> httpx.Response:
    return api.delete(f"{AP_PAYMENTS}/{payment['id']}", params={"updatedAt": payment["updatedAt"]})


def ap_open_invoices(api: ApiClient, vendor_id: int, currency_code: str) -> list[dict[str, Any]]:
    """Supplier invoices and Debit Memos a payment can clear, in due date and number order (MM-BR-961)."""
    params = {"vendorId": vendor_id, "currencyCode": currency_code}
    return expect(api.get(AP_OPEN_INVOICES, params=params), 200)


def create_vendor_return(
    api: ApiClient, gr_id: int, return_dt: dt.date, lines: list[tuple[int, int | str | Decimal]]
) -> httpx.Response:
    """POST a vendor return of a receipt. Lines are (goods receipt line ID, return qty), from the line's warehouse."""
    request = {
        "goodsReceiptId": gr_id,
        "returnDt": return_dt.isoformat(),
        "lines": [{"goodsReceiptLineId": line, "warehouseId": None, "returnQty": num(qty)} for line, qty in lines],
    }
    return api.post(VENDOR_RETURNS, json=request)


def get_vendor_return(api: ApiClient, return_id: int) -> dict[str, Any]:
    return expect(api.get(f"{VENDOR_RETURNS}/{return_id}"), 200)


def void_vendor_return(api: ApiClient, vendor_return: dict[str, Any]) -> httpx.Response:
    return api.post(
        f"{VENDOR_RETURNS}/{vendor_return['vendorReturnId']}/void", json={"updatedAt": vendor_return["updatedAt"]}
    )


# SD: sales order, shipment, sales invoice, AR receipt, Credit Memo ---------------------------------------------------


def save_set_components(api: ApiClient, set_item_cd: str, components: list[tuple[str, int]]) -> dict[str, Any]:
    """Adds the components (item code, qty per parent) to a Kit or Set item in one batch save."""
    request = {
        "added": [{"id": None, "itemCd": code, "qty": num(qty), "updatedAt": None} for code, qty in components],
        "updated": [],
        "deleted": [],
    }
    return expect(api.post(f"{SET_ITEMS}/batch", params={"itemCd": set_item_cd}, json=request), 200)


def create_sales_order(
    api: ApiClient,
    customer_id: int,
    so_dt: dt.date,
    lines: list[tuple[int, int | str | Decimal, int | str | Decimal]],
    tax_id: int,
    **fields: Any,
) -> httpx.Response:
    """POST a sales order. Lines are (item ID, qty, price) with the tax code.

    The price level question is answered no (SD-BR-010): a price that differs from the item's standard sales price
    saves without the 422 SD-W-010 question. fields adds header values, e.g. billingFlow="BILL_THEN_SHIP".
    """
    request: dict[str, Any] = {
        "customerId": customer_id,
        "soDt": so_dt.isoformat(),
        "lines": [
            {"itemId": item, "soQty": num(qty), "soPrc": num(prc), "taxCodeId": tax_id} for item, qty, prc in lines
        ],
        "updatePriceLevel": False,
    }
    request.update(fields)
    return api.post(SALES_ORDERS, json=request)


def get_sales_order(api: ApiClient, so_id: int) -> dict[str, Any]:
    return expect(api.get(f"{SALES_ORDERS}/{so_id}"), 200)


def so_update_request(so: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read sales order: the header as read (rep, ship-to) and every line unchanged with its id."""
    header = [
        "customerId",
        "soDt",
        "expShipDt",
        "dueDt",
        "currencyCode",
        "billingFlow",
        "rep",
        "terms",
        "shipVia",
        "freightCharge",
        "shipName",
        "shipAddr1",
        "shipAddr2",
        "shipCity",
        "shipState",
        "shipZipCode",
        "shipCountry",
        "shipPhone",
        "shipFax",
        "remarks",
        "updatedAt",
    ]
    request: dict[str, Any] = {name: so[name] for name in header}
    request["exchangeRate"] = num(so["exchangeRate"])
    request["lines"] = [
        {
            "id": line["id"],
            "itemId": line["itemId"],
            "itemName": line["itemName"],
            "soQty": num(line["soQty"]),
            "soPrc": num(line["soPrc"]),
            "dcCd": line["dcCd"] or "",
            "taxCodeId": line["taxCodeId"],
        }
        for line in so["lines"]
    ]
    request["updateCustomerShipTo"] = False
    request["updatePriceLevel"] = False
    request.update(changes)
    return request


def create_order_shipment(
    api: ApiClient,
    customer_id: int,
    ship_dt: dt.date,
    warehouse: int,
    lines: list[tuple[dict[str, Any], int | str | Decimal]],
) -> httpx.Response:
    """POST a shipment of sales order lines (SD-BR-172). Lines are (order line as read, qty).

    The price is not sent, so it comes from the order line. With the default billing flow SHIP_AND_BILL the invoice is
    made with the shipment (SD-BR-167). The ship-to zip code is sent as the screen fills it from the order or the
    customer (shipment.md No 14, required); the shipment's invoice copies it and requires it on a change.
    """
    request = {
        "customerId": customer_id,
        "shipDt": ship_dt.isoformat(),
        "warehouseId": warehouse,
        "shipZipCode": PARTNER_ZIP_CODE,
        "lines": [
            {"itemId": line["itemId"], "warehouseId": warehouse, "shipQty": num(qty), "salesOrderLineId": line["id"]}
            for line, qty in lines
        ],
    }
    return api.post(SHIPMENTS, json=request)


def get_shipment(api: ApiClient, shipment_id: int) -> dict[str, Any]:
    return expect(api.get(f"{SHIPMENTS}/{shipment_id}"), 200)


def shipment_update_request(shipment: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read shipment: the header as read and every saved line unchanged with its id (SD-BR-171)."""
    header = [
        "customerId",
        "shipDt",
        "warehouseId",
        "currencyCode",
        "shipVia",
        "shipName",
        "shipAddr1",
        "shipAddr2",
        "shipCity",
        "shipState",
        "shipZipCode",
        "shipCountry",
        "shipPhone",
        "remarks",
        "updatedAt",
    ]
    request: dict[str, Any] = {name: shipment[name] for name in header}
    request["exchangeRate"] = num(shipment["exchangeRate"])
    request["lines"] = [
        {
            "id": line["id"],
            "itemId": line["itemId"],
            "itemName": line["itemName"],
            "warehouseId": line["warehouseId"],
            "shipQty": num(line["shipQty"]),
            "shipPrc": num(line["shipPrc"]),
            "taxCodeId": line["taxCodeId"],
            "salesOrderLineId": line["salesOrderLineId"],
            "salesInvoiceLineId": line["salesInvoiceLineId"],
        }
        for line in shipment["lines"]
    ]
    request.update(changes)
    return request


def void_shipment(api: ApiClient, shipment: dict[str, Any]) -> httpx.Response:
    return api.post(f"{SHIPMENTS}/{shipment['id']}/void", json={"updatedAt": shipment["updatedAt"]})


def unbilled_shipment_lines(api: ApiClient, customer_id: int, currency_code: str) -> list[dict[str, Any]]:
    """SHIP_THEN_BILL shipment lines of the customer in the currency left to bill (SD-BR-115)."""
    params = {"customerId": customer_id, "currencyCode": currency_code}
    return expect(api.get(UNBILLED_SHIPMENT_LINES, params=params), 200)


def shipment_invoice_line(line: dict[str, Any], qty: int | str | Decimal) -> dict[str, Any]:
    """A new invoice line billing qty of an unbilled shipment line as read: item and price come from the shipment."""
    return {"itemId": line["itemId"], "dnQty": num(qty), "shipmentLineId": line["shipmentLineId"]}


def create_shipment_invoice(
    api: ApiClient, customer_id: int, dn_dt: dt.date, lines: list[tuple[dict[str, Any], int | str | Decimal]]
) -> httpx.Response:
    """POST a sales invoice of SHIP_THEN_BILL shipment lines. Lines are (unbilled line as read, qty to bill)."""
    request = {
        "customerId": customer_id,
        "dnDt": dn_dt.isoformat(),
        "lines": [shipment_invoice_line(line, qty) for line, qty in lines],
    }
    return api.post(SALES_INVOICES, json=request)


def direct_invoice_line(
    item_id: int, qty: int | str | Decimal, prc: int | str | Decimal, tax_id: int
) -> dict[str, Any]:
    """A new direct invoice line of an item that keeps no stock (a service item, SD-BR-116)."""
    return {"itemId": item_id, "dnQty": num(qty), "dnPrc": num(prc), "taxCodeId": tax_id}


def create_direct_invoice(
    api: ApiClient,
    customer_id: int,
    dn_dt: dt.date,
    lines: list[tuple[int, int | str | Decimal, int | str | Decimal]],
    tax_id: int,
    **header: Any,
) -> httpx.Response:
    """POST a sales invoice of direct lines (item ID, qty, price), without a shipment.

    header adds request values, e.g. currencyCode and exchangeRate for another currency than the customer's.
    """
    request: dict[str, Any] = {
        "customerId": customer_id,
        "dnDt": dn_dt.isoformat(),
        "lines": [direct_invoice_line(item, qty, prc, tax_id) for item, qty, prc in lines],
    }
    request.update(header)
    return api.post(SALES_INVOICES, json=request)


def get_sales_invoice(api: ApiClient, invoice_id: int) -> dict[str, Any]:
    return expect(api.get(f"{SALES_INVOICES}/{invoice_id}"), 200)


def invoice_update_request(invoice: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read sales invoice: the header as read (rep, ship-to), every saved line unchanged (SD-BR-107).

    Pass `lines` to send another line list.
    """
    header = [
        "customerId",
        "dnDt",
        "dueDt",
        "currencyCode",
        "warehouseId",
        "rep",
        "terms",
        "shipVia",
        "freightCharge",
        "shipName",
        "shipAddr1",
        "shipAddr2",
        "shipCity",
        "shipState",
        "shipZipCode",
        "shipCountry",
        "shipPhone",
        "shipFax",
        "remarks",
        "updatedAt",
    ]
    request: dict[str, Any] = {name: invoice[name] for name in header}
    request["exchangeRate"] = num(invoice["exchangeRate"])
    request["lines"] = [invoice_saved_line(line) for line in invoice["lines"]]
    request["updateCustomerShipTo"] = False
    request.update(changes)
    return request


def invoice_saved_line(line: dict[str, Any]) -> dict[str, Any]:
    """A saved invoice line as read, for a PUT body."""
    return {
        "id": line["id"],
        "itemId": line["itemId"],
        "itemName": line["itemName"],
        "dnQty": num(line["dnQty"]),
        "dnPrc": num(line["dnPrc"]),
        "dcCd": line["dcCd"] or "",
        "taxCodeId": line["taxCodeId"],
        "warehouseId": line["warehouseId"],
        "shipmentLineId": line["shipmentLineId"],
        "salesOrderLineId": line["salesOrderLineId"],
    }


def void_sales_invoice(api: ApiClient, invoice: dict[str, Any]) -> httpx.Response:
    return api.post(f"{SALES_INVOICES}/{invoice['id']}/void", json={"updatedAt": invoice["updatedAt"]})


def create_ar_receipt(
    api: ApiClient,
    customer_id: int,
    cls_dt: dt.date,
    receive_amt: int | str | Decimal,
    lines: list[tuple[int, int | str | Decimal, int | str | Decimal]],
    pay_method: str = "CHECK",
    **extra: Any,
) -> httpx.Response:
    """POST an AR receipt. Lines are (sales invoice ID, applied amount, discount). `extra` adds other body members."""
    request: dict[str, Any] = {
        "customerId": customer_id,
        "clsDt": cls_dt.isoformat(),
        "payMethod": pay_method,
        "receiveAmt": num(receive_amt),
        "lines": [{"salesInvoiceId": invoice, "clsAmt": num(cls), "dcAmt": num(dc)} for invoice, cls, dc in lines],
    }
    request.update(extra)
    return api.post(AR_RECEIPTS, json=request)


def get_ar_receipt(api: ApiClient, receipt_id: int) -> dict[str, Any]:
    return expect(api.get(f"{AR_RECEIPTS}/{receipt_id}"), 200)


def delete_ar_receipt(api: ApiClient, receipt: dict[str, Any]) -> httpx.Response:
    return api.delete(f"{AR_RECEIPTS}/{receipt['id']}", params={"updatedAt": receipt["updatedAt"]})


def ar_open_invoices(api: ApiClient, customer_id: int) -> list[dict[str, Any]]:
    return expect(api.get(AR_OPEN_INVOICES, params={"customerId": customer_id}), 200)


def credit_memo_line(item_id: int, qty: int | str | Decimal, prc: int | str | Decimal, tax_id: int) -> dict[str, Any]:
    """A new Credit Memo line, positive as the screen shows it (SD-BR-201)."""
    return {"itemId": item_id, "dnQty": num(qty), "dnPrc": num(prc), "taxCodeId": tax_id}


def create_credit_memo(
    api: ApiClient,
    customer_id: int,
    dn_dt: dt.date,
    reasons: list[bool],
    lines: list[tuple[int, int | str | Decimal, int | str | Decimal]],
    tax_id: int,
) -> httpx.Response:
    """POST a Credit Memo. Reasons are the eight checks in order (SD-BR-208); lines are (item ID, qty, price)."""
    request = {
        "customerId": customer_id,
        "dnDt": dn_dt.isoformat(),
        "reasons": reasons,
        "lines": [credit_memo_line(item, qty, prc, tax_id) for item, qty, prc in lines],
    }
    return api.post(CREDIT_MEMOS, json=request)


def get_credit_memo(api: ApiClient, cm_id: int) -> dict[str, Any]:
    return expect(api.get(f"{CREDIT_MEMOS}/{cm_id}"), 200)


def cm_update_request(cm: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read Credit Memo with every line as read (with its id)."""
    request: dict[str, Any] = {
        "customerId": cm["customerId"],
        "dnDt": cm["dnDt"],
        "rep": cm["rep"],
        "remarks": cm["remarks"],
        "reasons": cm["reasons"],
        "lines": [
            {
                "id": line["id"],
                "itemId": line["itemId"],
                "itemName": line["itemName"],
                "dnQty": num(line["dnQty"]),
                "dnPrc": num(line["dnPrc"]),
                "taxCodeId": line["taxCodeId"],
            }
            for line in cm["lines"]
        ],
        "updatedAt": cm["updatedAt"],
        "exchangeRate": num(cm["exchangeRate"]),
    }
    request.update(changes)
    return request


def delete_credit_memo(api: ApiClient, cm: dict[str, Any]) -> httpx.Response:
    return api.delete(f"{CREDIT_MEMOS}/{cm['id']}", params={"updatedAt": cm["updatedAt"]})


def credit_application(api: ApiClient, invoice_id: int, apply_flag: str = "I") -> dict[str, Any]:
    """The Credit Memo application window of the invoice and path (SD-BR-259); its updatedAt is the invoice's."""
    return expect(api.get(f"{SALES_INVOICES}/{invoice_id}/credit-applications", params={"applyFlag": apply_flag}), 200)


def put_credit_application(
    api: ApiClient,
    window: dict[str, Any],
    cls_dt: dt.date,
    lines: list[dict[str, Any]],
    apply_flag: str = "I",
) -> httpx.Response:
    """PUT the application of the invoice the window was read for. Saved lines left out of `lines` are deleted."""
    request = {"clsDt": cls_dt.isoformat(), "lines": lines, "updatedAt": window["updatedAt"]}
    return api.put(
        f"{SALES_INVOICES}/{window['salesInvoiceId']}/credit-applications",
        params={"applyFlag": apply_flag},
        json=request,
    )


# Localization and tax: currencies, exchange rates, tax areas, tax codes, business place ---------------------------


def tax_code_ids(api: ApiClient) -> dict[str, int]:
    """Every tax code of the company: code -> ID."""
    return {row["taxCode"]: row["id"] for row in expect(api.get(TAX_CODES), 200)}


def ensure_currency_in_use(api: ApiClient, code: str, country: str, name_en: str) -> dict[str, Any]:
    """The currency in use: added with its country when missing, set in use when it is not (BC-BR-411, BC-BR-428)."""
    rows = expect(api.get(CURRENCIES), 200)
    found = next((row for row in rows if row["currencyCode"] == code), None)
    if found is not None and found["useYn"]:
        return found
    if found is None:
        row = {"currencyCode": code, "decimals": None, "countryCode": country, "useYn": True, "names": {"en": name_en}}
        request = {"added": [row], "updated": [], "deleted": []}
    else:
        row = {
            "id": found["id"],
            "currencyCode": code,
            "decimals": found["decimals"],
            "countryCode": found["countryCode"] or country,
            "useYn": True,
            "names": None,
            "updatedAt": found["updatedAt"],
        }
        request = {"added": [], "updated": [row], "deleted": []}
    saved = api.post(f"{CURRENCIES}/batch", json=request)
    # Another xdist worker may have saved it first, so a refused save is judged by reading again
    rows = expect(api.get(CURRENCIES), 200) if saved.status_code != 200 else body(saved)
    found = next((row for row in rows if row["currencyCode"] == code and row["useYn"]), None)
    assert found is not None, describe(saved)
    return found


def ensure_exchange_rate(api: ApiClient, code: str, rate_dt: dt.date, rate: str | Decimal) -> None:
    """The rate of the currency and date (base currency per 1 unit, BC-BR-412): added, or changed to the value."""
    wanted = Decimal(str(rate))
    params = {"from": rate_dt.isoformat(), "to": rate_dt.isoformat(), "currencyCode": code}
    rows = expect(api.get(EXCHANGE_RATES, params=params), 200)
    found = next((row for row in rows if row["rateDt"] == rate_dt.isoformat()), None)
    if found is not None and dec(found["rate"]) == wanted:
        return
    row: dict[str, Any] = {"rateDt": rate_dt.isoformat(), "currencyCode": code, "rate": num(wanted)}
    if found is None:
        request = {"added": [row], "updated": [], "deleted": []}
    else:
        row.update(id=found["id"], updatedAt=found["updatedAt"])
        request = {"added": [], "updated": [row], "deleted": []}
    saved = api.post(f"{EXCHANGE_RATES}/batch", json=request, params=params)
    rows = body(saved) if saved.status_code == 200 else expect(api.get(EXCHANGE_RATES, params=params), 200)
    stored = [dec(row["rate"]) for row in rows if row["rateDt"] == rate_dt.isoformat()]
    assert stored == [wanted], describe(saved)


def create_tax_area(
    api: ApiClient, code: str, state: str, rates: list[tuple[dt.date, int | str | Decimal]]
) -> dict[str, Any]:
    """A US tax area with its rate lines (start date, percentage), BC-BR-512."""
    request = {
        "taxAreaCode": code,
        "taxAreaName": f"{code} AREA",
        "stateCode": state,
        "rates": [{"effectiveFrom": day.isoformat(), "rate": num(rate)} for day, rate in rates],
    }
    return expect(api.post(TAX_AREAS, json=request), 201)


def create_sales_tax_code(api: ApiClient, code: str, tax_area_id: int) -> int:
    """A SALES_TAX code that takes the rate of its tax area (BC-BR-503); returns its ID."""
    row = {"taxCode": code, "taxKind": "SALES_TAX", "taxAreaId": tax_area_id, "useYn": True, "names": {"en": code}}
    rows = expect(api.post(f"{TAX_CODES}/batch", json={"added": [row], "updated": [], "deleted": []}), 200)
    found = [r["id"] for r in rows if r["taxCode"] == code]
    assert found, f"Tax code {code} was not saved"
    return found[0]


def ensure_business_place_details(api: ApiClient, reg_no: str, ceo_name: str) -> dict[str, Any]:
    """The default business place has a registration number, name and CEO name (the tax invoice supplier, SD-BR-134).

    Values already there are kept; only empty ones are filled.
    """
    places = expect(api.get(BUSINESS_PLACES), 200)
    place = next((p for p in places if p["isDefault"]), places[0] if places else None)
    assert place is not None, "No business place in the test DB"
    if place["businessRegNo"] and place["ceoName"] and place["businessPlaceName"]:
        return place
    names = [
        "businessPlaceName",
        "businessRegNo",
        "subBusinessNo",
        "ceoName",
        "businessType",
        "businessItem",
        "addr1",
        "addr2",
        "city",
        "state",
        "zipCode",
        "telNo",
        "useYn",
        "updatedAt",
    ]
    request = {name: place[name] for name in names}
    request["businessRegNo"] = place["businessRegNo"] or reg_no
    request["ceoName"] = place["ceoName"] or ceo_name
    request["businessType"] = place["businessType"] or "SERVICE"
    request["businessItem"] = place["businessItem"] or "SOFTWARE"
    request["addr1"] = place["addr1"] or "TEST ADDRESS 1"
    saved = api.put(f"{BUSINESS_PLACES}/{place['id']}", json=request)
    if saved.status_code == 200:
        return body(saved)
    # A concurrent save is judged by reading again
    place = next(p for p in expect(api.get(BUSINESS_PLACES), 200) if p["id"] == place["id"])
    assert place["businessRegNo"], describe(saved)
    assert place["ceoName"], describe(saved)
    return place


def localization_setting(api: ApiClient) -> dict[str, Any]:
    return expect(api.get(LOCALIZATION_SETTING), 200)


def put_tax_calc_mode(api: ApiClient, mode: str) -> dict[str, Any]:
    """Sets the tax calculation unit DOCUMENT or LINE (BC-BR-543); every other setting row is sent back as read."""
    current = localization_setting(api)
    request = {
        "languages": current["languages"],
        "countryDecimals": current["countryDecimals"],
        "decimalSettings": current["decimalSettings"],
        "taxCalcMode": mode,
        "updatedAt": current["updatedAt"],
    }
    return expect(api.put(LOCALIZATION_SETTING, json=request), 200)


# Fields of UpdateCompanyRequest: the PUT refuses any other property with 400. defaultLangCode and timeZone are
# left out: they change on the localization setting only, and the PUT answers 400 BC-E-439 when either is sent
# (BC-BR-439)
COMPANY_UPDATE_FIELDS = (
    "name",
    "billto",
    "shipto",
    "contact",
    "telNo",
    "faxNo",
    "represent",
    "email",
    "countryCode",
    "baseCurrencyCode",
    "defaultBillingFlow",
    "updatedAt",
)


def company(api: ApiClient) -> dict[str, Any]:
    return expect(api.get(COMPANY), 200)


def put_company(api: ApiClient, **changes: Any) -> httpx.Response:
    """PUT the company as read (only the UpdateCompanyRequest fields, with its updatedAt) with the changes."""
    current = company(api)
    request = {name: current[name] for name in COMPANY_UPDATE_FIELDS}
    request.update(changes)
    return api.put(COMPANY, json=request)


def put_tax_included_default(api: ApiClient, value: bool) -> httpx.Response:
    """PUTs the VAT included default of new documents (BC-BR-550, KR only); other setting rows go back as read."""
    current = localization_setting(api)
    request = {
        "languages": current["languages"],
        "countryDecimals": current["countryDecimals"],
        "decimalSettings": current["decimalSettings"],
        "taxCalcMode": current["taxCalcMode"],
        "updatedAt": current["updatedAt"],
        "taxIncludedDefault": value,
    }
    return api.put(LOCALIZATION_SETTING, json=request)


def inventory_setting(api: ApiClient) -> dict[str, Any]:
    return expect(api.get(INVENTORY_SETTING), 200)


def put_inventory_setting(api: ApiClient, **changes: Any) -> dict[str, Any]:
    """Changes inventory setting values on the current row (GET, then PUT with its updatedAt)."""
    current = inventory_setting(api)
    request = {
        "negativeStockMode": current["negativeStockMode"],
        "overReceiptMode": current["overReceiptMode"],
        "allowCostAdjustmentEdit": current["allowCostAdjustmentEdit"],
        "updatedAt": current["updatedAt"],
    }
    request.update(changes)
    return expect(api.put(INVENTORY_SETTING, json=request), 200)


# MM: inventory month closing and cost adjustments (MM-UC-008, MM-UC-030) --------------------------------------------


def last_month_day(today: dt.date, day: int) -> dt.date:
    """Day `day` of the month before `today`'s month: `last_month_day(today, 10)` is M-1/10 of the scenarios."""
    end_of_last_month = today.replace(day=1) - dt.timedelta(days=1)
    return end_of_last_month.replace(day=day)


def year_month(day: dt.date) -> str:
    """The API month of a date, YYYY-MM."""
    return day.strftime("%Y-%m")


def db_year_month(day: dt.date) -> str:
    """The DB month of a date, YYYYMM (bc_company.close_year_month, mm_monthly_inventory.year_month)."""
    return day.strftime("%Y%m")


def closing_state(api: ApiClient) -> dict[str, Any]:
    """GET the closing state: lastClosedMonth, nextTargetMonth (YYYY-MM or null), draft, allowCostAdjustmentEdit."""
    return expect(api.get(INVENTORY_CLOSING), 200)


def calculate_closing(api: ApiClient, month: str) -> httpx.Response:
    """POST the closing calculation of a month (YYYY-MM): 201 makes a DRAFT cost adjustment (MM-BR-416)."""
    return api.post(f"{INVENTORY_CLOSING}/calculate", json={"yearMonth": month})


def close_inventory(api: ApiClient, month: str, cost_adjustment_id: int) -> httpx.Response:
    """POST the closing confirm of a month with the DRAFT cost adjustment (MM-BR-418)."""
    return api.post(f"{INVENTORY_CLOSING}/close", json={"yearMonth": month, "costAdjustmentId": cost_adjustment_id})


def cancel_closing(api: ApiClient, month: str) -> httpx.Response:
    """POST the cancel of the last closed month (MM-BR-403)."""
    return api.post(f"{INVENTORY_CLOSING}/cancel", json={"yearMonth": month})


def get_cost_adjustment(api: ApiClient, cost_adjustment_id: int) -> dict[str, Any]:
    return expect(api.get(f"{COST_ADJUSTMENTS}/{cost_adjustment_id}"), 200)


def put_cost_adjustment_line(
    api: ApiClient, cost_adjustment_id: int, line: dict[str, Any], adjust_amt: int | str | Decimal, reason: str | None
) -> httpx.Response:
    """PUT the adjustment amount of a cost adjustment line as read (with its updatedAt, MM-BR-420)."""
    request = {"adjustAmt": num(adjust_amt), "editReason": reason, "updatedAt": line["updatedAt"]}
    return api.put(f"{COST_ADJUSTMENTS}/{cost_adjustment_id}/lines/{line['lineId']}", json=request)


def num(value: Any) -> int | float:
    """A number for a request body: Decimal is not JSON, and a float keeps short decimals like 12.345 exact in JSON."""
    if isinstance(value, int):
        return value
    d = Decimal(str(value)) if not isinstance(value, Decimal) else value
    return int(d) if d == d.to_integral_value() else float(d)


def dec(value: Any) -> Decimal:
    """A number from a body or DB row as Decimal (ints from JSON stay exact)."""
    return value if isinstance(value, Decimal) else Decimal(str(value))
