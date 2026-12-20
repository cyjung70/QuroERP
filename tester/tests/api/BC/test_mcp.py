"""BC-TS-013: MCP read tools — no token, the 7 read tools, a sales user gets no purchase prices, another company sees
nothing, and every tool call is logged as AI.

Scenario BC-TS-013 (tester/docs/scenarios/BC/BC-TS-013.md, docs/architecture/mcp-server.md). Admin A is the test admin
(`api`). Sales user S has the shared role R (`role_r`) changed to the sales order screen, read only, so the test is
serial. Company B is a company this test makes through the company API (`api_company`, BC-TS-009 prior data 2). Step 6
expects a tool error, so the test runs through `error_lang` in ko and en (S uses that language); each run makes its own
item, partners, orders, user and company B. The call log is checked with SELECT only.
"""

from __future__ import annotations

from collections import Counter
from typing import Any

import psycopg
import pytest

from quro_tester.api import ApiClient, problem_code
from quro_tester.data import (
    approved_purchase_order,
    company_today,
    create_customer,
    create_goods_receipt,
    create_sales_order,
    create_stock_item,
    create_vendor,
    dec,
    expect,
    receipt_line,
    tax_code_id,
    warehouse_id,
)
from quro_tester.mcp_client import McpClient, post_without_token, result_text, structured, tool_error_code
from quro_tester.users import create_user, menu_ids, new_password, ok, set_role_menus

SALES_ORDER_SCREEN = "/sd/sales-order"

ITEM_SEARCH = "item_search"
ITEM_GET = "item_get"
PARTNER_SEARCH = "partner_search"
PARTNER_GET = "partner_get"
STOCK_ON_HAND = "stock_on_hand"
SALES_ORDER_STATUS = "sales_order_status"
PURCHASE_ORDER_STATUS = "purchase_order_status"
# The read tools of step 1 (mcp-server.md 3장); no write tool in 1.1 (BC-BR-691)
READ_TOOLS = {
    ITEM_SEARCH,
    ITEM_GET,
    PARTNER_SEARCH,
    PARTNER_GET,
    STOCK_ON_HAND,
    SALES_ORDER_STATUS,
    PURCHASE_ORDER_STATUS,
}
# item_get returns these fields only: never a price or cost (BC-BR-693)
ITEM_FIELDS = {"itemCode", "itemName", "unit", "itemType", "validFlag", "itemClass", "lotManaged", "barcode"}

UNAUTHORIZED = "AUTH-006"
FORBIDDEN = "Common-E-007"
AI = "AI"

# Prior data 3 (scenario "사전 데이터")
STOCK_QTY = 10
RECEIPT_PRC = 7
SO_QTY = 5
SO_PRC = 12
PO_QTY = 8
PO_PRC = 7
# Step 9 asks for more than the maximum; the tool reads it as 200 (BC-BR-695)
OVER_LIMIT = 500
WAREHOUSE = "MAIN"

COMPANY_SQL = "SELECT id FROM bc_company WHERE company_code = %s"
USER_SQL = "SELECT id FROM sys_app_user WHERE company_id = %s AND userid = %s"
ONHAND_SQL = "SELECT coalesce(sum(onhand_qty), 0) FROM mm_onhand WHERE item_id = %s"
LAST_LOG_SQL = "SELECT coalesce(max(id), 0) FROM sys_mcp_call_log"
LOG_SQL = """
SELECT tool_name, app_user_id, company_id, client_type, result_code FROM sys_mcp_call_log
WHERE id > %s AND app_user_id = ANY(%s) ORDER BY id
"""
LOG_COLUMNS_SQL = """
SELECT column_name FROM information_schema.columns
WHERE table_schema = current_schema() AND table_name = 'sys_mcp_call_log'
"""
# Words that would name a column holding tool argument values (mcp-server.md 5장: never logged)
ARGUMENT_WORDS = ("arg", "param", "input", "query", "request", "body")


def _one(db: psycopg.Connection, sql: str, *args: Any) -> Any:
    with db.cursor() as cur:
        cur.execute(sql, args)
        return cur.fetchone()


def _all(db: psycopg.Connection, sql: str, *args: Any) -> list[tuple[Any, ...]]:
    with db.cursor() as cur:
        cur.execute(sql, args)
        return cur.fetchall()


def _company_code(run_id: str, tag: str) -> str:
    """QB + the run ID's last 6 characters + M + the language tag: 10 characters, ^[A-Z0-9_-]+$."""
    return f"QB{run_id[-6:]}M{tag}"


def _ok_result(client: McpClient, tool: str, arguments: dict[str, Any]) -> dict[str, Any]:
    """A successful tool call: not a tool error, and its JSON object."""
    result = client.call_tool(tool, arguments)
    assert not result.isError, f"{tool} -> tool error {tool_error_code(result)}"
    return structured(result)


def _prior_data(api: ApiClient, key: str, base_codes: dict[str, list[str]]) -> dict[str, Any]:
    """Prior data 3: item MCP-<run_id>, customer C1, vendor V1, a receipt of 10 into W1, a sales order and a PO."""
    today = company_today(api)
    no_tax = tax_code_id(api)
    main = warehouse_id(api, WAREHOUSE)
    item = create_stock_item(api, key, base_codes["ITEM_CLASS"][0])
    customer = create_customer(api, f"C1-{key}", no_tax)
    vendor = create_vendor(api, f"V1-{key}", no_tax)
    lines = [receipt_line(item["id"], STOCK_QTY, RECEIPT_PRC, main)]
    expect(create_goods_receipt(api, vendor["id"], today, main, lines), 201)
    so = expect(create_sales_order(api, customer["id"], today, [(item["id"], SO_QTY, SO_PRC)], no_tax), 201)
    po = approved_purchase_order(api, vendor["id"], today, item["id"], PO_QTY, PO_PRC)
    return {"item": item, "so": so, "po": po}


@pytest.mark.api
@pytest.mark.serial
@pytest.mark.ts("BC-TS-013")
@pytest.mark.br("BC-BR-691")
@pytest.mark.br("BC-BR-693")
@pytest.mark.br("BC-BR-694")
@pytest.mark.br("BC-BR-695")
@pytest.mark.br("BC-BR-696")
@pytest.mark.br("BC-BR-697")
def test_mcp_read_tools_hide_purchase_prices_and_other_companies_and_log_ai_calls(
    api, error_lang, user_client, role_r, api_company, db, settings, run_id, base_codes
):
    lang = error_lang.lang
    tag = lang[0].upper()
    role_id, _ = role_r

    # Prior data 2: R reads the sales order screen only (no purchase order screen); S has R
    so_menu = menu_ids(api, SALES_ORDER_SCREEN)[SALES_ORDER_SCREEN]
    ok(set_role_menus(api, role_id, {so_menu: False}))
    user_id = f"t{run_id}-mcp-{lang}".lower()
    p0, p1 = new_password(), new_password()
    create_user(api, user_id, p0, role_id)
    s_client = user_client(lang)
    ok(s_client.login(user_id, p0))
    ok(s_client.change_password(p0, p1))
    ok(s_client.login(user_id, p1))

    # Prior data 3 and 4: company A's data, then company B and its first admin
    key = f"MCP-{run_id}-{tag}"
    data = _prior_data(api, key, base_codes)
    item_code = data["item"]["itemCd"]
    so_no, po_no = data["so"]["soNo"], data["po"]["poNo"]
    b_client = api_company(_company_code(run_id, tag), lang)

    company_a = _one(db, COMPANY_SQL, settings.company_code)[0]
    a_user = _one(db, USER_SQL, company_a, settings.user.strip().lower())[0]
    s_user = _one(db, USER_SQL, company_a, user_id)[0]
    b_user = _one(db, USER_SQL, b_client.company_id, "adminb")[0]
    last_log = _one(db, LAST_LOG_SQL)[0]

    a_mcp = McpClient.of(api)
    s_mcp = McpClient.of(s_client, lang)
    b_mcp = McpClient.of(b_client)

    # 1: no token, 401 AUTH-006 before any MCP work (BC-BR-696)
    r = post_without_token(error_lang)
    assert (r.status_code, problem_code(r)) == (401, UNAUTHORIZED), f"POST /mcp -> {r.status_code}"
    assert "jsonrpc" not in r.text

    # 2: the 7 read tools and nothing else (BC-BR-691)
    assert {t.name for t in a_mcp.list_tools()} == READ_TOOLS

    # 3: item_get has no price or cost field (BC-BR-693)
    item = _ok_result(a_mcp, ITEM_GET, {"itemCode": item_code})["item"]
    assert item is not None, f"{ITEM_GET}: item {item_code} not found"
    assert set(item) == ITEM_FIELDS
    assert (item["itemCode"], item["itemName"], item["itemType"]) == (
        item_code,
        data["item"]["itemName"],
        data["item"]["itemType"],
    )
    assert item["unit"] == data["item"]["unit"]

    # 4: stock on hand in W1 is 10, the same as mm_onhand
    stock = _ok_result(a_mcp, STOCK_ON_HAND, {"itemCode": item_code})
    rows = stock["items"]
    assert {row["itemCode"] for row in rows} == {item_code}
    in_main = sum((dec(row["onHandQty"]) for row in rows if row["warehouseCode"] == WAREHOUSE), dec(0))
    assert in_main == STOCK_QTY
    assert sum((dec(row["onHandQty"]) for row in rows), dec(0)) == dec(_one(db, ONHAND_SQL, data["item"]["id"])[0])
    assert stock["truncated"] is False

    # 5: S reads the sales order with its price and progress
    orders = _ok_result(s_mcp, SALES_ORDER_STATUS, {"soNo": so_no})["items"]
    assert [o["soNo"] for o in orders] == [so_no]
    line = orders[0]["lines"][0]
    assert (line["itemCode"], dec(line["price"])) == (item_code, SO_PRC)
    assert (dec(line["orderQty"]), dec(line["shippedQty"]), dec(line["openShipQty"])) == (SO_QTY, 0, SO_QTY)

    # 6: S has no purchase order screen: tool error Common-E-007 and no PO data or price (BC-BR-693)
    result = s_mcp.call_tool(PURCHASE_ORDER_STATUS, {"poNo": po_no})
    assert result.isError is True
    assert tool_error_code(result) == FORBIDDEN
    denied = structured(result)
    assert "items" not in denied
    assert "item" not in denied
    assert po_no not in result_text(result)

    # 7, 8: company B's admin finds nothing of company A (BC-BR-693)
    assert _ok_result(b_mcp, ITEM_GET, {"itemCode": item_code})["item"] is None
    other = _ok_result(b_mcp, PURCHASE_ORDER_STATUS, {"poNo": po_no})
    assert other["items"] == []
    assert po_no not in str(other)

    # 9: limit 500 is read as 200; the run's item is the only match (BC-BR-695)
    found = _ok_result(a_mcp, ITEM_SEARCH, {"query": item_code, "limit": OVER_LIMIT})
    assert [i["itemCode"] for i in found["items"]] == [item_code]
    assert found["truncated"] is False

    # 10: one AI row per tool call of steps 3-9 (tools/list is no tool call), no argument value column (BC-BR-694, 697)
    logs = _all(db, LOG_SQL, last_log, [a_user, s_user, b_user])
    assert Counter((tool, user) for tool, user, *_ in logs) == Counter(
        {
            (ITEM_GET, a_user): 1,
            (STOCK_ON_HAND, a_user): 1,
            (SALES_ORDER_STATUS, s_user): 1,
            (PURCHASE_ORDER_STATUS, s_user): 1,
            (ITEM_GET, b_user): 1,
            (PURCHASE_ORDER_STATUS, b_user): 1,
            (ITEM_SEARCH, a_user): 1,
        }
    )
    assert {client_type for *_, client_type, _ in logs} == {AI}
    by_call = {(tool, user): (company, code) for tool, user, company, _, code in logs}
    assert by_call[(PURCHASE_ORDER_STATUS, s_user)] == (company_a, FORBIDDEN)
    assert by_call[(SALES_ORDER_STATUS, s_user)] == (company_a, None)
    assert by_call[(ITEM_GET, b_user)][0] == b_client.company_id
    assert by_call[(PURCHASE_ORDER_STATUS, b_user)][0] == b_client.company_id
    columns = [c for (c,) in _all(db, LOG_COLUMNS_SQL)]
    assert columns, "sys_mcp_call_log is not in the test DB"
    assert not [c for c in columns if any(word in c for word in ARGUMENT_WORDS)], columns
