"""BC-TS-010: draft sales orders and shipments do not move stock, and unconfirming goes from the last step back.

Scenario BC-TS-010 (tester/docs/scenarios/BC/BC-TS-010.md, docs/architecture/document-state.md). The drafts are made
through the API with `draft: true`. The error steps (3, 5, 7, 13) go through `error_lang`, so the test runs in ko and
en; the business keys carry run_id and the language. Stock and `sys_outbox_event` are checked with SELECT only.
"""

from __future__ import annotations

import datetime as dt
from typing import Any

import httpx
import psycopg
import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    PARTNER_ZIP_CODE,
    SALES_ORDERS,
    SHIPMENTS,
    code_in_use,
    company_today,
    create_customer,
    create_item,
    create_unplanned_receipt,
    dec,
    expect,
    expect_problem,
    get_sales_order,
    get_shipment,
    inventory_setting,
    tax_code_id,
    warehouse_id,
)

HOME_SUMMARY = "/api/home/summary"

DRAFT = "DR"
CONFIRMED = "CF"
ALREADY_CONFIRMED = "BC-E-601"
IS_DRAFT = "BC-E-602"
NEXT_STEP_EXISTS = "BC-E-603"
DRAFT_PICKED = "BC-E-604"
ISSUE_POSTED = "GoodsIssuePosted"
ISSUE_REVERSED = "GoodsIssueReversed"
SHIPMENT_DOC = "SH"

# Prior data 2 and the steps' quantities (scenario "사전 데이터", "단계")
STOCK_QTY = 10
ORDER_QTY = 4
ORDER_PRC = 9

SO_SQL = "SELECT confirm_status, confirmed_at, confirmed_by FROM sd_sales_order WHERE id = %s"
SHIPMENT_COUNT_SQL = "SELECT count(*) FROM sd_shipment WHERE customer_id = %s"
SHIPMENT_ROW_SQL = "SELECT count(*) FROM sd_shipment WHERE id = %s"
ONHAND_SQL = "SELECT coalesce(sum(onhand_qty), 0) FROM mm_onhand WHERE item_id = %s"
OUTBOX_SQL = "SELECT event_type FROM sys_outbox_event WHERE doc_type = %s AND doc_id = %s ORDER BY id"


def _one(db: psycopg.Connection, sql: str, *args: Any) -> Any:
    with db.cursor() as cur:
        cur.execute(sql, args)
        return cur.fetchone()


def _onhand(db: psycopg.Connection, item_id: int) -> Any:
    return dec(_one(db, ONHAND_SQL, item_id)[0])


def _events(db: psycopg.Connection, doc_type: str, doc_id: int) -> list[str]:
    with db.cursor() as cur:
        cur.execute(OUTBOX_SQL, (doc_type, doc_id))
        return [row[0] for row in cur.fetchall()]


def _pending(api: ApiClient) -> dict[str, Any]:
    return expect(api.get(HOME_SUMMARY), 200)["pendingConfirm"]


def _shipment(
    api: ApiClient, customer_id: int, ship_dt: dt.date, warehouse: int, line: dict[str, Any], draft: bool
) -> httpx.Response:
    """POST a shipment of one sales order line with the order quantity; `draft` makes it a draft (BC-BR-601)."""
    request: dict[str, Any] = {
        "customerId": customer_id,
        "shipDt": ship_dt.isoformat(),
        "warehouseId": warehouse,
        "shipZipCode": PARTNER_ZIP_CODE,
        "lines": [
            {
                "itemId": line["itemId"],
                "warehouseId": warehouse,
                "shipQty": ORDER_QTY,
                "salesOrderLineId": line["id"],
            }
        ],
    }
    if draft:
        request["draft"] = True
    return api.post(SHIPMENTS, json=request)


def _confirm(client: ApiClient, base: str, doc: dict[str, Any]) -> httpx.Response:
    return client.post(f"{base}/{doc['id']}/confirm", json={"version": doc["updatedAt"]})


def _unconfirm(client: ApiClient, base: str, doc: dict[str, Any]) -> httpx.Response:
    return client.post(f"{base}/{doc['id']}/unconfirm", json={"version": doc["updatedAt"]})


@pytest.mark.scenario
@pytest.mark.ts("BC-TS-010")
@pytest.mark.br("BC-BR-601")
@pytest.mark.br("BC-BR-602")
@pytest.mark.br("BC-BR-603")
@pytest.mark.br("BC-BR-605")
@pytest.mark.br("BC-BR-607")
@pytest.mark.br("BC-BR-608")
@pytest.mark.br("BC-BR-610")
@pytest.mark.br("BC-BR-611")
def test_draft_sales_skip_stock_and_unconfirm_goes_from_the_last_step(api, error_lang, db, run_id, base_codes):
    assert inventory_setting(api)["negativeStockMode"] == "DENY", "BC-TS-010 runs in the negative stock mode DENY"
    tag = error_lang.lang[0].upper()
    today = company_today(api)
    no_tax = tax_code_id(api)
    main = warehouse_id(api)

    # Prior data 1: customer CTS10-, stock item ITS10- (18 characters at most) and the warehouse MAIN
    customer = create_customer(api, f"CTS10-{run_id}{tag}", no_tax)
    item = create_item(api, f"ITS10-{run_id}{tag}", base_codes["ITEM_CLASS"][0], "INVENTORY")
    # Prior data 2: an unplanned receipt of 10 (a screen save is confirmed)
    dept = code_in_use(api, "DEPARTMENT")
    expect(create_unplanned_receipt(api, today, dept, main, item["id"], STOCK_QTY, STOCK_QTY * ORDER_PRC), 201)
    assert _onhand(db, item["id"]) == STOCK_QTY
    # Prior data 3: the pending confirmation counts before this test's drafts
    base_orders = _pending(api)["salesOrders"]
    assert base_orders is not None, "the test admin has no sales order menu (BC-BR-611)"

    # 1: a draft order gets its number at once and stays DR (BC-BR-601, BC-BR-602)
    order_request = {
        "customerId": customer["id"],
        "soDt": today.isoformat(),
        "lines": [{"itemId": item["id"], "soQty": ORDER_QTY, "soPrc": ORDER_PRC, "taxCodeId": no_tax}],
        "updatePriceLevel": False,
        "draft": True,
    }
    order = expect(api.post(SALES_ORDERS, json=order_request), 201)
    assert order["confirmStatus"] == DRAFT
    assert order["soNo"]
    assert _one(db, SO_SQL, order["id"])[0] == DRAFT

    # 2: the home counts the draft order (BC-BR-611). Tests in other workers may add drafts at the same time, so the
    # count is at least the base + 1
    assert _pending(api)["salesOrders"] >= base_orders + 1

    # 3: a shipment cannot pick a line of a draft order (BC-BR-603)
    problem = expect_problem(
        _shipment(error_lang, customer["id"], today, main, order["lines"][0], draft=False), 422, DRAFT_PICKED
    )
    assert order["soNo"] in problem["args"]
    assert _one(db, SHIPMENT_COUNT_SQL, customer["id"])[0] == 0

    # 4: confirm (BC-BR-605); confirmed_at and confirmed_by are filled with the signed-in user
    confirmed = expect(_confirm(api, SALES_ORDERS, order), 200)
    assert confirmed["confirmStatus"] == CONFIRMED
    status, confirmed_at, confirmed_by = _one(db, SO_SQL, order["id"])
    assert status == CONFIRMED
    assert confirmed_at is not None
    assert confirmed_by == order["createdBy"]

    # 5: the same request again: already confirmed
    expect_problem(_confirm(error_lang, SALES_ORDERS, order), 409, ALREADY_CONFIRMED)

    # 6: a draft shipment of the confirmed order moves no stock and writes no posting event (BC-BR-601). Line ids may
    # change on confirmation, so the order is read again (document-state.md 3)
    order = get_sales_order(api, order["id"])
    shipment = expect(_shipment(api, customer["id"], today, main, order["lines"][0], draft=True), 201)
    assert shipment["confirmStatus"] == DRAFT
    assert _onhand(db, item["id"]) == STOCK_QTY
    assert _events(db, SHIPMENT_DOC, shipment["id"]) == []

    # 7: the order cannot be unconfirmed while a next step exists, a draft included (BC-BR-607)
    problem = expect_problem(_unconfirm(error_lang, SALES_ORDERS, order), 422, NEXT_STEP_EXISTS)
    assert problem["args"][-1] == shipment["shipNo"]
    assert _one(db, SO_SQL, order["id"])[0] == CONFIRMED

    # 8: bulk confirm of the draft shipment issues the stock and writes the posting event (BC-BR-605, BC-BR-606)
    shipment = get_shipment(api, shipment["id"])
    bulk = {"items": [{"id": shipment["id"], "version": shipment["updatedAt"]}], "confirmWarnings": False}
    results = expect(api.post(f"{SHIPMENTS}/confirm", json=bulk), 200)["results"]
    assert results[0]["ok"] is True, results[0]
    assert _onhand(db, item["id"]) == STOCK_QTY - ORDER_QTY
    assert _events(db, SHIPMENT_DOC, shipment["id"]).count(ISSUE_POSTED) == 1

    # 9: the order has a next step, so the screen keeps its unconfirm button off (BC-BR-610)
    assert get_sales_order(api, order["id"])["canUnconfirm"] is False

    # 10: the shipment, the last step, is unconfirmed first: stock back, a reversal event (BC-BR-608)
    shipment = get_shipment(api, shipment["id"])
    unconfirmed = expect(_unconfirm(api, SHIPMENTS, shipment), 200)
    assert unconfirmed["confirmStatus"] == DRAFT
    assert _onhand(db, item["id"]) == STOCK_QTY
    assert _events(db, SHIPMENT_DOC, shipment["id"]).count(ISSUE_REVERSED) == 1

    # 11: the draft shipment is deleted, not voided (BC-BR-604)
    r = api.delete(f"{SHIPMENTS}/{shipment['id']}", params={"updatedAt": unconfirmed["updatedAt"]})
    assert r.status_code == 204, r.status_code
    assert _one(db, SHIPMENT_ROW_SQL, shipment["id"])[0] == 0

    # 12: now the order is unconfirmed; confirmed_at is cleared (BC-BR-608)
    order = get_sales_order(api, order["id"])
    assert order["canUnconfirm"] is True
    reverted = expect(_unconfirm(api, SALES_ORDERS, order), 200)
    assert reverted["confirmStatus"] == DRAFT
    status, confirmed_at, confirmed_by = _one(db, SO_SQL, order["id"])
    assert (status, confirmed_at, confirmed_by) == (DRAFT, None, None)

    # 13: the same request again: the order is a draft
    expect_problem(_unconfirm(error_lang, SALES_ORDERS, order), 409, IS_DRAFT)
