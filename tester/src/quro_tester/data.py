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
CUSTOMERS = "/api/sd/customers"
SHIPMENTS = "/api/sd/shipments"

DEFAULT_WAREHOUSE = "MAIN"
NO_TAX = "NONE"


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


def create_vendor(api: ApiClient, key: str, tax_id: int) -> dict[str, Any]:
    return expect(api.post(VENDORS, json={"vName": f"{key} VENDOR", "taxCodeId": tax_id}), 201)


def create_customer(api: ApiClient, key: str, tax_id: int) -> dict[str, Any]:
    return expect(api.post(CUSTOMERS, json={"cName": f"{key} CUSTOMER", "taxCodeId": tax_id}), 201)


def create_stock_item(api: ApiClient, key: str, item_class: str) -> dict[str, Any]:
    """An Inventory item that is taxable (country-neutral, architecture.md "국가"), with no stock and no cost."""
    request = {
        "itemCd": key,
        "itemName": f"{key} ITEM",
        "itemType": "INVENTORY",
        "itemClass": item_class,
        "taxable": True,
    }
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
) -> httpx.Response:
    """A shipment with one line entered directly, without a sales order (SD-BR-173)."""
    request = {
        "customerId": customer_id,
        "shipDt": ship_dt.isoformat(),
        "warehouseId": warehouse,
        "lines": [
            {
                "itemId": item_id,
                "warehouseId": warehouse,
                "shipQty": num(qty),
                "shipPrc": num(prc),
                "taxCodeId": tax_id,
            }
        ],
    }
    return api.post(SHIPMENTS, json=request)


def create_supplier_invoice(
    api: ApiClient,
    vendor_id: int,
    invoice_dt: dt.date,
    lines: list[tuple[int, int | str | Decimal, int | str | Decimal]],
) -> httpx.Response:
    """A supplier invoice matching receipt lines. Lines are (goods receipt line ID, qty, price)."""
    request = {
        "vendorId": vendor_id,
        "invoiceDt": invoice_dt.isoformat(),
        "taxInvoiceReceived": False,
        "lines": [{"goodsReceiptLineId": line, "qty": num(qty), "prc": num(prc)} for line, qty, prc in lines],
    }
    return api.post(SUPPLIER_INVOICES, json=request)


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


def num(value: Any) -> int | float:
    """A number for a request body: Decimal is not JSON, and a float keeps short decimals like 12.345 exact in JSON."""
    if isinstance(value, int):
        return value
    d = Decimal(str(value)) if not isinstance(value, Decimal) else value
    return int(d) if d == d.to_integral_value() else float(d)


def dec(value: Any) -> Decimal:
    """A number from a body or DB row as Decimal (ints from JSON stay exact)."""
    return value if isinstance(value, Decimal) else Decimal(str(value))
