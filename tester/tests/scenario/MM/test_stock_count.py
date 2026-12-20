"""MM stock count and unplanned receipt checks: book qty at the count date, sign of qty, item type, date lock.

Scenario MM-TS-009 (tester/docs/scenarios/MM/MM-TS-009.md). D0 is today in the company time zone, D1 yesterday and D2
the day before. The expected book qty, amounts and on-hand are the scenario's values, not calculated again. Stock
movements are checked only with SELECT on the test DB.
"""

from __future__ import annotations

import datetime as dt
import re
from dataclasses import dataclass
from decimal import Decimal
from typing import Any

import httpx
import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    UNPLANNED_RECEIPTS,
    code_in_use,
    create_item,
    create_unplanned_receipt,
    dec,
    expect,
    expect_problem,
    get_item,
    num,
    save_set_components,
)

STOCK_COUNTS = "/api/mm/stock-counts"
CT_NO = re.compile(r"^CT\d{4}\d{6}$")

# Prerequisite data of the scenario
U1_QTY = 10
U1_AMT = 100
U2_QTY = 5
U2_AMT = 50
KIT_COMPONENT_QTY = 1

# Inputs of the steps
COUNT_QTY = 8
SERVICE_COUNT_QTY = 1
KIT_COUNT_QTY = 1
NEGATIVE_COUNT_QTY = -1
NEGATIVE_RECEIPT_QTY = -3
NEGATIVE_RECEIPT_AMT = 0
SERVICE_RECEIPT_QTY = 1
SERVICE_RECEIPT_AMT = 10
ZERO_QTY_RECEIPT_QTY = 0
ZERO_QTY_RECEIPT_AMT = 50

# Expected results (scenario table "기대 결과")
ONHAND_BEFORE_COUNT = Decimal(15)
MOVING_AVERAGE_COST = Decimal(10)
BOOK_QTY = Decimal(10)
BOOK_AMT = Decimal(100)
DIF_QTY = Decimal(-2)
DIF_AMT = Decimal(-20)
COUNT_AMT = Decimal(80)
ONHAND_AFTER_COUNT = Decimal(13)
REVERSAL_QTY = Decimal(2)
ONHAND_AFTER_DELETE = Decimal(15)


@dataclass(frozen=True)
class CountData:
    """The scenario's prerequisite data: items I, SV, Kit K, receipts U1 (D2) and U2 (D0), and the dates."""

    d0: dt.date
    d1: dt.date
    d2: dt.date
    dept: str
    warehouse: int
    item: dict[str, Any]
    service: dict[str, Any]
    kit_item: dict[str, Any]
    u1: dict[str, Any]


def _prepare(api: ApiClient, mm, data_key: str, item_class: str) -> CountData:
    d0 = mm.today
    d1 = d0 - dt.timedelta(days=1)
    d2 = d0 - dt.timedelta(days=2)
    main = mm.main_warehouse_id
    dept = code_in_use(api, "DEPARTMENT")
    item = create_item(api, f"{data_key}I", item_class, "INVENTORY")
    service = create_item(api, f"{data_key}SV", item_class, "SERVICE")
    kit_item = create_item(api, f"{data_key}K", item_class, "KIT")
    save_set_components(api, kit_item["itemCd"], [(item["itemCd"], KIT_COMPONENT_QTY)])
    u1 = expect(create_unplanned_receipt(api, d2, dept, main, item["id"], U1_QTY, U1_AMT), 201)
    expect(create_unplanned_receipt(api, d0, dept, main, item["id"], U2_QTY, U2_AMT), 201)
    read = get_item(api, item["id"])
    assert dec(read["onhandQty"]) == ONHAND_BEFORE_COUNT
    assert dec(read["mvgCost"]) == MOVING_AVERAGE_COST
    return CountData(d0, d1, d2, dept, main, item, service, kit_item, u1)


def _create_count(client: ApiClient, ct_dt: dt.date, warehouse: int, item_id: int, qty: int) -> httpx.Response:
    request = {"ctDt": ct_dt.isoformat(), "warehouseId": warehouse, "lines": [{"itemId": item_id, "newQty": num(qty)}]}
    return client.post(STOCK_COUNTS, json=request)


def _get_count(api: ApiClient, count_id: int) -> dict[str, Any]:
    return expect(api.get(f"{STOCK_COUNTS}/{count_id}"), 200)


def _count_update_request(count: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read count, every line unchanged, then the given changes."""
    header = count["header"]
    request = {
        "ctDt": header["ctDt"],
        "warehouseId": header["warehouseId"],
        "remarks": header["remarks"],
        "lines": [
            {
                "itemId": line["itemId"],
                "newQty": num(line["newQty"]),
                "locationId": line["locationId"],
                "lotId": line["lotId"],
            }
            for line in count["lines"]
        ],
        "updatedAt": header["updatedAt"],
    }
    request.update(changes)
    return request


def _ur_update_request(ur: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read unplanned receipt, every saved line unchanged (MM-BR-206), then the given changes."""
    request = {
        "urDt": ur["urDt"],
        "dept": ur["dept"],
        "requestor": ur["requestor"],
        "remarks": ur["remarks"],
        "warehouseId": ur["warehouseId"],
        "lines": [
            {
                "id": line["id"],
                "itemId": line["itemId"],
                "urQty": num(line["urQty"]),
                "urAmt": num(line["urAmt"]),
                "warehouseId": line["warehouseId"],
                "locationId": line["locationId"],
                "lotId": line["lotId"],
            }
            for line in ur["lines"]
        ],
        "updatedAt": ur["updatedAt"],
    }
    request.update(changes)
    return request


def _movements(db: psycopg.Connection, item_id: int, mov_type: str | None = None) -> list[dict[str, Any]]:
    sql = (
        "SELECT id, mov_type, warehouse_id, qty, document_dt, ref_key, parent_movement_id FROM mm_goods_movement"
        " WHERE item_id = %s"
    )
    params: tuple[Any, ...] = (item_id,)
    if mov_type is not None:
        sql += " AND mov_type = %s"
        params = (item_id, mov_type)
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql + " ORDER BY id", params)
        return cur.fetchall()


def _count_lines(db: psycopg.Connection, item_id: int) -> int:
    with db.cursor() as cur:
        cur.execute("SELECT count(*) FROM mm_stock_count_line WHERE item_id = %s", (item_id,))
        return cur.fetchone()[0]


def _receipt_lines(db: psycopg.Connection, item_id: int) -> int:
    with db.cursor() as cur:
        cur.execute("SELECT count(*) FROM mm_unplanned_receipt_line WHERE item_id = %s", (item_id,))
        return cur.fetchone()[0]


def _ct_date(db: psycopg.Connection, count_id: int) -> dt.date:
    with db.cursor() as cur:
        cur.execute("SELECT ct_dt FROM mm_stock_count WHERE id = %s", (count_id,))
        return cur.fetchone()[0]


def _ur_date(db: psycopg.Connection, ur_id: int) -> dt.date:
    with db.cursor() as cur:
        cur.execute("SELECT ur_dt FROM mm_unplanned_receipt WHERE id = %s", (ur_id,))
        return cur.fetchone()[0]


pytestmark = [
    pytest.mark.scenario,
    pytest.mark.ts("MM-TS-009"),
    pytest.mark.br("MM-BR-008"),
    pytest.mark.br("MM-BR-201"),
    pytest.mark.br("MM-BR-202"),
    pytest.mark.br("MM-BR-204"),
    pytest.mark.br("MM-BR-205"),
    pytest.mark.br("MM-BR-301"),
    pytest.mark.br("MM-BR-302"),
    pytest.mark.br("MM-BR-303"),
    pytest.mark.br("MM-BR-305"),
    pytest.mark.br("MM-BR-306"),
    pytest.mark.br("MM-BR-307"),
    pytest.mark.br("MM-BR-601"),
    pytest.mark.br("MM-BR-604"),
]


def test_count_takes_book_qty_at_count_date_and_delete_reverses_it(api, db, mm, data_key, base_codes):
    data = _prepare(api, mm, data_key, base_codes["ITEM_CLASS"][0])
    item_id = data.item["id"]

    # 1. Count of I at D1: the book qty is the movements up to D1 (10), not the on-hand when saving (15)
    count = expect(_create_count(api, data.d1, data.warehouse, item_id, COUNT_QTY), 201)
    header = count["header"]
    assert CT_NO.match(header["ctNo"]), header["ctNo"]
    assert len(count["lines"]) == 1
    line = count["lines"][0]
    assert dec(line["oldQty"]) == BOOK_QTY
    assert dec(line["oldAmt"]) == BOOK_AMT
    assert dec(line["difQty"]) == DIF_QTY
    assert dec(line["difAmt"]) == DIF_AMT
    assert dec(line["newAmt"]) == COUNT_AMT

    # DB: one CT movement of -2 dated D1 in MAIN
    moves = _movements(db, item_id, "CT")
    assert len(moves) == 1
    original = moves[0]
    assert original["warehouse_id"] == data.warehouse
    assert original["qty"] == DIF_QTY
    assert original["document_dt"] == data.d1
    assert original["parent_movement_id"] is None

    # 2. On-hand after the count
    assert dec(get_item(api, item_id)["onhandQty"]) == ONHAND_AFTER_COUNT

    # 10. Delete C: the original movement stays, a reversal of +2 points to it
    saved = _get_count(api, header["id"])
    r = api.delete(f"{STOCK_COUNTS}/{header['id']}", params={"updatedAt": saved["header"]["updatedAt"]})
    expect(r, 204)
    moves = _movements(db, item_id, "CT")
    assert len(moves) == 2
    assert moves[0] == original
    reversal = moves[1]
    assert reversal["qty"] == REVERSAL_QTY
    assert reversal["parent_movement_id"] == original["id"]

    # 11. On-hand is back
    assert dec(get_item(api, item_id)["onhandQty"]) == ONHAND_AFTER_DELETE


def test_count_and_unplanned_receipt_refuse_wrong_qty_item_type_and_date_change(
    api, db, error_lang, mm, data_key, base_codes
):
    data = _prepare(api, mm, data_key, base_codes["ITEM_CLASS"][0])
    item_id = data.item["id"]
    service_id = data.service["id"]
    kit_id = data.kit_item["id"]

    # 1. Count C of I at D1 (the refused change of step 6 needs it)
    count = expect(_create_count(api, data.d1, data.warehouse, item_id, COUNT_QTY), 201)
    count_id = count["header"]["id"]
    ct_moves = _movements(db, item_id, "CT")
    assert len(ct_moves) == 1
    item_lines = _count_lines(db, item_id)

    # 3. A Service item has no stock to count
    expect_problem(_create_count(error_lang, data.d1, data.warehouse, service_id, SERVICE_COUNT_QTY), 422, "MM-E-306")
    assert _count_lines(db, service_id) == 0

    # 4. A Kit item is not counted either (a Set counts its own stock, MM-BR-306)
    expect_problem(_create_count(error_lang, data.d1, data.warehouse, kit_id, KIT_COUNT_QTY), 422, "MM-E-306")
    assert _count_lines(db, kit_id) == 0

    # 5. A count qty below 0 is refused
    expect_problem(_create_count(error_lang, data.d1, data.warehouse, item_id, NEGATIVE_COUNT_QTY), 422, "MM-E-305")
    assert _count_lines(db, item_id) == item_lines

    # 6. The count date cannot change: C and its movement stay at D1
    request = _count_update_request(_get_count(api, count_id), ctDt=data.d0.isoformat())
    expect_problem(error_lang.put(f"{STOCK_COUNTS}/{count_id}", json=request), 422, "MM-E-307")
    assert _ct_date(db, count_id) == data.d1
    assert _movements(db, item_id, "CT") == ct_moves

    # 7. An unplanned receipt qty below 0 is refused
    ur_lines = _receipt_lines(db, item_id)
    r = create_unplanned_receipt(
        error_lang, data.d0, data.dept, data.warehouse, item_id, NEGATIVE_RECEIPT_QTY, NEGATIVE_RECEIPT_AMT
    )
    expect_problem(r, 422, "MM-E-201")
    assert _receipt_lines(db, item_id) == ur_lines

    # 8. A Service item is not received into stock
    r = create_unplanned_receipt(
        error_lang, data.d0, data.dept, data.warehouse, service_id, SERVICE_RECEIPT_QTY, SERVICE_RECEIPT_AMT
    )
    expect_problem(r, 422, "MM-E-202")
    assert _receipt_lines(db, service_id) == 0
    assert _movements(db, service_id) == []

    # 9. The receipt date cannot change: U1 and its movement stay at D2
    u1_id = data.u1["id"]
    u1 = expect(api.get(f"{UNPLANNED_RECEIPTS}/{u1_id}"), 200)
    ur_moves = _movements(db, item_id, "UR")
    new_date = data.d2 - dt.timedelta(days=1)
    request = _ur_update_request(u1, urDt=new_date.isoformat())
    expect_problem(error_lang.put(f"{UNPLANNED_RECEIPTS}/{u1_id}", json=request), 422, "MM-E-205")
    assert _ur_date(db, u1_id) == data.d2
    assert _movements(db, item_id, "UR") == ur_moves
    assert [m["document_dt"] for m in ur_moves if m["ref_key"] == u1["urNo"]] == [data.d2]

    # 12. Qty 0 with an amount only is refused: no receipt, no movement, the moving average cost stays
    moves_before = _movements(db, item_id)
    r = create_unplanned_receipt(
        error_lang, data.d0, data.dept, data.warehouse, item_id, ZERO_QTY_RECEIPT_QTY, ZERO_QTY_RECEIPT_AMT
    )
    expect_problem(r, 422, "MM-E-201")
    assert _receipt_lines(db, item_id) == ur_lines
    assert _movements(db, item_id) == moves_before
    assert dec(get_item(api, item_id)["mvgCost"]) == MOVING_AVERAGE_COST
