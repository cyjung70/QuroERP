"""BC-TS-011: draft goods receipts — field errors at once, per-document results of bulk confirm, unconfirm checks.

Scenario BC-TS-011 (tester/docs/scenarios/BC/BC-TS-011.md, docs/architecture/document-state.md, validation.md). The
error steps (1, 5, 8) go through `error_lang`, so the flow runs in ko and en; the business keys carry run_id and the
language. Step 6 needs a user whose role reads the receipt screen only; the role is a shared one changed by `role_r`, so
that step is a serial test of its own on a receipt it makes. Stock is checked with SELECT only.
"""

from __future__ import annotations

import datetime as dt
from typing import Any

import httpx
import psycopg
import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    GOODS_RECEIPTS,
    approved_purchase_order,
    company_today,
    create_customer,
    create_direct_shipment,
    create_goods_receipt,
    create_stock_item,
    create_vendor,
    dec,
    expect,
    expect_problem,
    inventory_setting,
    receipt_line,
    tax_code_id,
    warehouse_id,
)
from quro_tester.users import create_user, menu_ids, new_password, ok, set_role_menus

GOODS_RECEIPT_SCREEN = "/mm/goods-receipt"

DRAFT = "DR"
CONFIRMED = "CF"
MAX_LENGTH = "Validation.MaxLength"
CODE_NOT_FOUND = "Validation.CodeNotFound"
REQUIRED = "Validation.Required"
TOO_MANY = "BC-E-605"
FORBIDDEN = "Common-E-007"
# Negative stock in the mode DENY (inventory architecture, MM-BR-001)
NEGATIVE_STOCK = "MM-E-001"

# mm_goods_receipt.ref_no "AS IS 크기" (docs/architecture/database-tables/MM.md)
REF_NO_MAX = 18
# An item id no item has
MISSING_ITEM_ID = 999_999_999_999
# Bulk confirm takes 200 documents at most (BC-BR-606)
BULK_MAX = 200

# Prior data 1 and the steps' quantities (scenario "사전 데이터", "단계")
PO_QTY = 10
PO_PRC = 5
DRAFT2_QTY = 6
DRAFT3_QTY = 4
ISSUE_PRC = 9

GR_SQL = "SELECT confirm_status FROM mm_goods_receipt WHERE id = %s"
GR_COUNT_SQL = "SELECT count(*) FROM mm_goods_receipt WHERE vendor_id = %s"
ONHAND_SQL = "SELECT coalesce(sum(onhand_qty), 0) FROM mm_onhand WHERE item_id = %s"


def _one(db: psycopg.Connection, sql: str, *args: Any) -> Any:
    with db.cursor() as cur:
        cur.execute(sql, args)
        return cur.fetchone()


def _onhand(db: psycopg.Connection, item_id: int) -> Any:
    return dec(_one(db, ONHAND_SQL, item_id)[0])


def _status(db: psycopg.Connection, gr_id: int) -> str:
    return _one(db, GR_SQL, gr_id)[0]


def _draft(
    client: ApiClient, vendor_id: int, gr_dt: dt.date | None, warehouse: int, lines: list[dict[str, Any]], **fields: Any
) -> httpx.Response:
    """POST a draft goods receipt (BC-BR-601). gr_dt None leaves the receipt date empty, which a draft keeps."""
    request: dict[str, Any] = {
        "vendorId": vendor_id,
        "grDt": gr_dt.isoformat() if gr_dt else None,
        "warehouseId": warehouse,
        "lines": lines,
        "draft": True,
    }
    request.update(fields)
    return client.post(GOODS_RECEIPTS, json=request)


def _unconfirm(client: ApiClient, gr: dict[str, Any]) -> httpx.Response:
    return client.post(f"{GOODS_RECEIPTS}/{gr['id']}/unconfirm", json={"version": gr["updatedAt"]})


@pytest.mark.api
@pytest.mark.ts("BC-TS-011")
@pytest.mark.br("BC-BR-604")
@pytest.mark.br("BC-BR-605")
@pytest.mark.br("BC-BR-606")
@pytest.mark.br("BC-BR-608")
@pytest.mark.br("BC-BR-681")
@pytest.mark.br("BC-BR-683")
def test_draft_receipts_field_errors_bulk_confirm_and_unconfirm_negative_stock(api, error_lang, db, run_id, base_codes):
    assert inventory_setting(api)["negativeStockMode"] == "DENY", "BC-TS-011 runs in the negative stock mode DENY"
    tag = error_lang.lang[0].upper()
    today = company_today(api)
    no_tax = tax_code_id(api)
    main = warehouse_id(api)

    # Prior data 1: vendor VTS11-, stock item ITS11-, the warehouse MAIN and an approved order of 10
    vendor = create_vendor(api, f"VTS11-{run_id}{tag}", no_tax)
    item = create_stock_item(api, f"ITS11-{run_id}{tag}", base_codes["ITEM_CLASS"][0])
    po = approved_purchase_order(api, vendor["id"], today, item["id"], PO_QTY, PO_PRC)
    po_line = po["lines"][0]["id"]

    # 1: a draft still checks lengths and codes, and returns every field error at once (BC-BR-604, BC-BR-683)
    too_long = f"R{run_id}".ljust(REF_NO_MAX + 1, "X")
    missing_item = receipt_line(MISSING_ITEM_ID, 1, PO_PRC, main)
    problem = expect(_draft(error_lang, vendor["id"], today, main, [missing_item], refNo=too_long), 400)
    errors = sorted(problem.get("errors") or [], key=lambda e: e["row"])
    assert [(e["row"], e["column"], e["reason"]) for e in errors] == [
        (0, "refNo", MAX_LENGTH),
        (1, "itemId", CODE_NOT_FOUND),
    ], errors
    assert dec(errors[0]["args"][0]) == REF_NO_MAX
    assert _one(db, GR_COUNT_SQL, vendor["id"])[0] == 0

    # 2: a draft without the receipt date saves; required checks wait for the confirmation (BC-BR-604)
    gr2 = expect(
        _draft(api, vendor["id"], None, main, [receipt_line(item["id"], DRAFT2_QTY, PO_PRC, main, po_line)]), 201
    )
    assert gr2["confirmStatus"] == DRAFT
    assert _onhand(db, item["id"]) == 0

    # 3: a complete draft
    gr3 = expect(
        _draft(api, vendor["id"], today, main, [receipt_line(item["id"], DRAFT3_QTY, PO_PRC, main, po_line)]), 201
    )
    assert gr3["confirmStatus"] == DRAFT
    assert _onhand(db, item["id"]) == 0

    # 4: bulk confirm gives one result per document; 2 fails on the receipt date, 3 is confirmed (BC-BR-605, 606)
    bulk = {
        "items": [{"id": gr2["id"], "version": gr2["updatedAt"]}, {"id": gr3["id"], "version": gr3["updatedAt"]}],
        "confirmWarnings": False,
    }
    results = {r["id"]: r for r in expect(api.post(f"{GOODS_RECEIPTS}/confirm", json=bulk), 200)["results"]}
    assert results[gr2["id"]]["ok"] is False
    assert any(e["column"] == "grDt" and e["reason"] == REQUIRED for e in results[gr2["id"]].get("errors") or []), (
        results[gr2["id"]]
    )
    assert results[gr3["id"]]["ok"] is True, results[gr3["id"]]
    assert _status(db, gr2["id"]) == DRAFT
    assert _status(db, gr3["id"]) == CONFIRMED
    assert _onhand(db, item["id"]) == DRAFT3_QTY

    # 5: more than 200 documents in one request (BC-BR-606)
    gr3 = expect(api.get(f"{GOODS_RECEIPTS}/{gr3['id']}"), 200)
    too_many = {"items": [{"id": gr3["id"], "version": gr3["updatedAt"]}] * (BULK_MAX + 1), "confirmWarnings": False}
    expect_problem(error_lang.post(f"{GOODS_RECEIPTS}/confirm", json=too_many), 400, TOO_MANY)

    # 7: an issue of 4 leaves no stock. The API has no unplanned issue, so a direct shipment issues it
    customer = create_customer(api, f"CTS11-{run_id}{tag}", no_tax)
    expect(create_direct_shipment(api, customer["id"], today, main, item["id"], DRAFT3_QTY, ISSUE_PRC, no_tax), 201)
    assert _onhand(db, item["id"]) == 0

    # 8: unconfirming the receipt would take the stock below 0: refused, nothing changes (BC-BR-608)
    gr3 = expect(api.get(f"{GOODS_RECEIPTS}/{gr3['id']}"), 200)
    expect_problem(_unconfirm(error_lang, gr3), 422, NEGATIVE_STOCK)
    assert _status(db, gr3["id"]) == CONFIRMED
    assert _onhand(db, item["id"]) == 0


@pytest.mark.api
@pytest.mark.serial
@pytest.mark.ts("BC-TS-011")
@pytest.mark.br("BC-BR-609")
def test_read_only_user_cannot_unconfirm_receipt(api, error_lang, user_client, role_r, db, run_id, base_codes):
    lang = error_lang.lang
    tag = lang[0].upper()
    today = company_today(api)
    no_tax = tax_code_id(api)
    main = warehouse_id(api)

    # Prior data 2: a user whose role reads the goods receipt screen only (BC-BR-214)
    role_id, _ = role_r
    gr_menu = menu_ids(api, GOODS_RECEIPT_SCREEN)[GOODS_RECEIPT_SCREEN]
    ok(set_role_menus(api, role_id, {gr_menu: False}))
    user_id = f"t{run_id}-gr-{lang}".lower()
    p0, p1 = new_password(), new_password()
    create_user(api, user_id, p0, role_id)
    client = user_client(lang)
    ok(client.login(user_id, p0))
    ok(client.change_password(p0, p1))
    ok(client.login(user_id, p1))

    # A confirmed receipt (a save without draft is confirmed)
    vendor = create_vendor(api, f"VTS11-{run_id}{tag}6", no_tax)
    item = create_stock_item(api, f"ITS11-{run_id}{tag}6", base_codes["ITEM_CLASS"][0])
    gr = expect(
        create_goods_receipt(api, vendor["id"], today, main, [receipt_line(item["id"], DRAFT3_QTY, PO_PRC, main)]), 201
    )
    assert gr["confirmStatus"] == CONFIRMED

    # 6: unconfirm needs Full Access on the receipt screen (BC-BR-609)
    expect_problem(_unconfirm(client, gr), 403, FORBIDDEN)
    assert _status(db, gr["id"]) == CONFIRMED
