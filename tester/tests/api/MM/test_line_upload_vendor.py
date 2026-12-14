"""MM-TS-014: unplanned receipt line file checks, a saved payment line cannot change, vendor memo and delete.

Not serial: it changes no company-wide setting. No country marker: tax code NONE, whole prices and amounts.
Errors are checked in ko and en (error_lang) by code; every run makes its own data. DB checks are SELECT only.
"""

from __future__ import annotations

from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    UNPLANNED_RECEIPTS,
    VENDORS,
    code_in_use,
    company_today,
    create_goods_receipt,
    create_item,
    create_stock_item,
    create_supplier_invoice,
    create_vendor,
    dec,
    expect,
    expect_problem,
    num,
    receipt_line,
    tax_code_id,
    unique_key,
    warehouse_id,
)

AP_PAYMENTS = "/api/mm/ap-payments"
LINE_UPLOADS = f"{UNPLANNED_RECEIPTS}/line-uploads"

# Values the vendor API sends back that a PUT takes (UpdateVendorRequest)
VENDOR_FIELDS = (
    "contact",
    "contact2",
    "phone1",
    "phone2",
    "phone3",
    "faxNo",
    "email",
    "terms",
    "validFlag",
    "remarks",
    "addr1",
    "addr2",
    "city",
    "state",
    "country",
    "zipCode",
    "shipAddr1",
    "shipAddr2",
    "shipCity",
    "shipState",
    "shipCountry",
    "shipZipCode",
    "vendorPrice",
    "currencyCode",
    "taxCodeId",
    "taxPartyType",
    "businessRegNo",
    "ceoName",
    "businessType",
    "businessItem",
    "taxIncluded",
    "updatedAt",
)


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any] | None:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchone()


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _upload_lines(client: ApiClient, warehouse: int, rows: list[str]) -> Any:
    """POST a line file of the rows (UTF-8 CSV, no heading) for the header warehouse; nothing is saved (MM-BR-211)."""
    content = ("\n".join(rows) + "\n").encode()
    return client.post(
        LINE_UPLOADS, params={"warehouseId": warehouse}, files={"file": ("lines.csv", content, "text/csv")}
    )


def _row_no(error: dict[str, Any]) -> int:
    """The line number of an error row: `row` in the file upload rule (api.md), `lineNo` in the line file contract."""
    return error["row"] if "row" in error else error["lineNo"]


def _payment_update(payment: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read payment, every saved line unchanged with its id."""
    request = {
        "vendorId": payment["vendorId"],
        "clsDt": payment["clsDt"],
        "payMethod": payment["payMethod"],
        "currencyCode": payment["currencyCode"],
        "exchangeRate": num(payment["exchangeRate"]),
        "refNo": payment["refNo"],
        "payAmt": num(payment["payAmt"]),
        "remarks": payment["remarks"],
        "lines": [
            {"id": line["id"], "supplierInvoiceId": line["supplierInvoiceId"], "clsAmt": num(line["clsAmt"])}
            for line in payment["lines"]
        ],
        "updatedAt": payment["updatedAt"],
    }
    request.update(changes)
    return request


@pytest.fixture
def data(api: ApiClient, run_id: str, base_codes: dict[str, list[str]]) -> dict[str, Any]:
    """MM-TS-014 "사전 데이터": vendor V, items I (UL..), SV, receipt G (10 x 10), invoice F (100), payment P (F 30)."""
    key = unique_key(run_id)
    today = company_today(api)
    no_tax = tax_code_id(api)
    main = warehouse_id(api)
    item_class = base_codes["ITEM_CLASS"][0]

    vendor = create_vendor(api, f"{key}V", no_tax)
    item = create_stock_item(api, f"UL{key}", item_class)
    service = create_item(api, f"{key}S", item_class, "SERVICE")
    g = expect(create_goods_receipt(api, vendor["id"], today, main, [receipt_line(item["id"], 10, 10, main)]), 201)
    # refNo is required and unique per vendor (MM-BR-764)
    f = expect(
        create_supplier_invoice(api, vendor["id"], today, [(g["lines"][0]["id"], 10, 10)], ref_no=f"{key}F"), 201
    )
    assert dec(f["totAmt"]) == 100

    # Pay amount 50 keeps 20 unapplied, so a line of 50 in step 3 breaks no rule but MM-BR-956
    payment = {
        "vendorId": vendor["id"],
        "clsDt": today.isoformat(),
        "payMethod": code_in_use(api, "AP_PAYMENT_METHOD"),
        "currencyCode": None,
        "exchangeRate": None,
        "refNo": None,
        "payAmt": 50,
        "remarks": None,
        "lines": [{"id": None, "supplierInvoiceId": f["id"], "clsAmt": 30}],
        "updatedAt": None,
    }
    p = expect(api.post(AP_PAYMENTS, json=payment), 201)
    assert [dec(line["clsAmt"]) for line in p["lines"]] == [30]

    return {"main": main, "vendor": vendor, "item": item, "service": service, "f": f, "p": p}


@pytest.mark.api
@pytest.mark.ts("MM-TS-014")
@pytest.mark.br("MM-BR-209")
@pytest.mark.br("MM-BR-856")
@pytest.mark.br("MM-BR-857")
@pytest.mark.br("MM-BR-956")
def test_line_upload_payment_line_and_vendor(api, db, error_lang, run_id, data):
    main, vendor, item, service, f, p = (data[k] for k in ("main", "vendor", "item", "service", "f", "p"))
    code = item["itemCd"]

    def receipts_of_item() -> tuple[int, int]:
        return (
            _count(db, "SELECT count(*) FROM mm_unplanned_receipt_line WHERE item_id = %s", item["id"]),
            _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s", item["id"]),
        )

    # Only receipt G's stock movement so far
    before = receipts_of_item()
    assert before == (0, 1)

    # 1. One good line: a line candidate, nothing saved
    result = expect(_upload_lines(api, main, [f"{code},2,20"]), 200)
    assert result["errors"] == []
    assert len(result["lines"]) == 1
    line = result["lines"][0]
    assert line["itemId"] == item["id"]
    assert dec(line["urQty"]) == 2
    assert dec(line["urAmt"]) == 20
    assert receipts_of_item() == before

    # 3. A saved payment line cannot change
    payment = expect(api.get(f"{AP_PAYMENTS}/{p['id']}"), 200)
    request = _payment_update(payment)
    request["lines"][0]["clsAmt"] = 50
    expect_problem(error_lang.put(f"{AP_PAYMENTS}/{p['id']}", json=request), 422, "MM-E-956")
    stored = _one(db, "SELECT cls_amt FROM mm_ap_clear WHERE ap_payment_id = %s", p["id"])
    assert stored["cls_amt"] == 30
    assert _one(db, "SELECT bal_amt FROM mm_supplier_invoice WHERE id = %s", f["id"])["bal_amt"] == 70

    # 4-5. The vendor memo is saved
    memo = f"memo {run_id}"
    current = expect(api.get(f"{VENDORS}/{vendor['id']}"), 200)
    request = {name: current[name] for name in VENDOR_FIELDS}
    request["remarks"] = memo
    expect(api.put(f"{VENDORS}/{vendor['id']}", json=request), 200)
    current = expect(api.get(f"{VENDORS}/{vendor['id']}"), 200)
    assert current["remarks"] == memo

    # 6. A vendor with receipts and payments cannot be deleted; the message says to set it not in use
    r = error_lang.delete(f"{VENDORS}/{vendor['id']}", params={"updatedAt": current["updatedAt"]})
    problem = expect_problem(r, 422, "MM-E-857")
    assert problem["args"][0] == current["vName"]
    assert _count(db, "SELECT count(*) FROM bc_vendor WHERE id = %s", vendor["id"]) == 1


@pytest.mark.api
@pytest.mark.ts("MM-TS-014")
@pytest.mark.br("MM-BR-210")
def test_line_upload_wrong_lines_answer_mm_e_210(api, db, error_lang, run_id, data):
    # The step's API answer does not exist yet: the Harness decision gives the blocking task, whose ID replaces this
    pytest.skip(
        "MM-TS-014 step 2 expects the api.md upload result {rowCount, lines, errors[{row, column, value, reason}], "
        "code}; the line upload answers {lines, errors[{lineNo, value, reason}]} without code (Q-20261214-05)"
    )
    main, item, service = (data[k] for k in ("main", "item", "service"))
    code = item["itemCd"]
    before = (
        _count(db, "SELECT count(*) FROM mm_unplanned_receipt_line WHERE item_id = %s", item["id"]),
        _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s", item["id"]),
    )

    # 2. Three wrong lines out of four: no line candidate; 1+1 is not worked out as 2
    rows = [f"{code},2,20", f"NOITEM{run_id},1,10", f"{code},1+1,10", f"{service['itemCd']},1,10"]
    result = expect(_upload_lines(error_lang, main, rows), 200)
    assert result.get("code") == "MM-E-210"
    assert result["lines"] == []
    errors = sorted(result["errors"], key=_row_no)
    assert [(_row_no(e), e["reason"]) for e in errors] == [(2, "NOT_FOUND"), (3, "QTY"), (4, "NOT_STOCK")]
    assert (
        _count(db, "SELECT count(*) FROM mm_unplanned_receipt_line WHERE item_id = %s", item["id"]),
        _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s", item["id"]),
    ) == before
