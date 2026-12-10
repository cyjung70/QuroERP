"""MM purchase flow: purchase order -> goods receipt -> shipment issue, split and over receipt, receipt delete.

Scenarios MM-TS-001, MM-TS-002 and MM-TS-003 (tester/docs/scenarios/MM/). Stock movements are checked only with SELECT
on the test DB; data changes go through the API. Expected values are the ones the scenario documents give.
"""

from __future__ import annotations

import datetime as dt
import re
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    GOODS_RECEIPTS,
    approve_purchase_order,
    approved_purchase_order,
    create_direct_shipment,
    create_goods_receipt,
    create_purchase_order,
    dec,
    delete_goods_receipt,
    expect,
    expect_problem,
    get_goods_receipt,
    get_item,
    get_purchase_order,
    gr_update_request,
    open_po_lines,
    receipt_line,
)

NEGATIVE_STOCK_MODES = ["ALLOW_IN_MONTH", "DENY"]
OVER_RECEIPT_MODES = ["DENY", "WARN"]


def _movements(db: psycopg.Connection, item_id: int) -> list[dict[str, Any]]:
    """Every stock movement of the item, oldest first."""
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(
            "SELECT id, document_no, document_dt, mov_type, warehouse_id, qty, prc, negative_stock, ref_key, ref_seq,"
            " parent_movement_id FROM mm_goods_movement WHERE item_id = %s ORDER BY id",
            (item_id,),
        )
        return cur.fetchall()


def _onhand(db: psycopg.Connection, item_id: int, warehouse_id: int | None = None) -> Decimal:
    """On-hand qty of the item over its Location and Lot rows (in one warehouse when given)."""
    sql = "SELECT coalesce(sum(onhand_qty), 0) FROM mm_onhand WHERE item_id = %s"
    params: tuple[Any, ...] = (item_id,)
    if warehouse_id is not None:
        sql += " AND warehouse_id = %s"
        params = (item_id, warehouse_id)
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any] | None:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchone()


def _po_line_db(db: psycopg.Connection, po_line_id: int) -> dict[str, Any]:
    row = _one(
        db,
        "SELECT l.po_qty, l.receipt_qty, h.status FROM mm_purchase_order_line l"
        " JOIN mm_purchase_order h ON h.id = l.purchase_order_id WHERE l.id = %s",
        po_line_id,
    )
    assert row is not None
    return row


def _open_line(lines: list[dict[str, Any]], po_line_id: int) -> dict[str, Any] | None:
    return next((x for x in lines if x["purchaseOrderLineId"] == po_line_id), None)


def _vendor_receipts(api: ApiClient, vendor_id: int) -> list[dict[str, Any]]:
    return expect(api.get(GOODS_RECEIPTS, params={"vendorId": vendor_id}), 200)


# MM-TS-001 ----------------------------------------------------------------------------------------------------


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.country("US")
@pytest.mark.ts("MM-TS-001")
@pytest.mark.br("MM-BR-005")
@pytest.mark.br("MM-BR-015")
@pytest.mark.br("MM-BR-017")
@pytest.mark.br("MM-BR-018")
@pytest.mark.br("MM-BR-106")
@pytest.mark.br("MM-BR-108")
@pytest.mark.br("MM-BR-109")
@pytest.mark.br("MM-BR-110")
@pytest.mark.br("MM-BR-111")
@pytest.mark.br("MM-BR-112")
@pytest.mark.br("MM-BR-607")
@pytest.mark.br("SD-BR-111")
@pytest.mark.parametrize("negative_stock_mode", NEGATIVE_STOCK_MODES, indirect=True)
def test_purchase_receive_and_ship_within_onhand_moves_stock_at_moving_cost(
    api, db, negative_stock_mode, mm, vendor, stock_item, customer
):
    item_id = stock_item["id"]
    main = mm.main_warehouse_id
    yymm = mm.today.strftime("%y%m")

    # 1. New purchase order: draft, PO number, server-computed amounts
    po = expect(create_purchase_order(api, vendor["id"], mm.today, [(item_id, 10, "12.345")]), 201)
    assert re.fullmatch(rf"PO{yymm}\d{{6}}", po["poNo"]), po["poNo"]
    assert po["status"] == "DR"
    assert dec(po["lines"][0]["poAmt"]) == Decimal("123.45")
    assert dec(po["totPoAmt"]) == Decimal("123.45")
    po_line_id = po["lines"][0]["id"]

    # 2. Approve
    po = expect(approve_purchase_order(api, po), 200)
    assert po["status"] == "PO"
    assert dec(po["lines"][0]["receivedQty"]) == 0
    approved = _one(db, "SELECT approved_at, approved_by FROM mm_purchase_order WHERE id = %s", po["id"])
    assert approved is not None
    assert approved["approved_at"] is not None
    assert approved["approved_by"]

    # 3. Receive the whole PO line into MAIN
    gr = expect(
        create_goods_receipt(
            api, vendor["id"], mm.today, main, [receipt_line(item_id, 10, "12.345", main, po_line_id)]
        ),
        201,
    )
    assert re.fullmatch(rf"GR{yymm}\d{{6}}", gr["grNo"]), gr["grNo"]
    assert dec(gr["totGrAmt"]) == Decimal("123.45")
    assert "balAmt" not in gr  # a receipt has no balance (MM-BR-112)
    moves = _movements(db, item_id)
    assert len(moves) == 1
    receipt = moves[0]
    assert receipt["mov_type"] == "GR"
    assert receipt["warehouse_id"] == main
    assert receipt["qty"] == 10
    assert receipt["prc"] == Decimal("12.345")
    assert re.fullmatch(rf"ID{yymm}\d{{10}}", receipt["document_no"]), receipt["document_no"]
    assert receipt["negative_stock"] is False

    # 4. The PO is fully received
    po = get_purchase_order(api, po["id"])
    assert po["status"] == "CL"
    assert dec(po["lines"][0]["receivedQty"]) == 10

    # 5. Ship 4 on a direct line (no sales order)
    expect(create_direct_shipment(api, customer["id"], mm.today, main, item_id, 4, 20, mm.no_tax_id), 201)
    issues = [m for m in _movements(db, item_id) if m["mov_type"] == "DN"]
    assert len(issues) == 1
    assert issues[0]["qty"] == -4
    assert issues[0]["prc"] == Decimal("12.345")  # the moving average cost at that time
    assert issues[0]["negative_stock"] is False

    # 6. Item: on-hand, moving average cost, standard purchase price
    item = get_item(api, item_id)
    assert dec(item["onhandQty"]) == 6
    assert dec(item["mvgCost"]) == Decimal("12.345")
    assert dec(item["usdPrc"]) == Decimal("12.345")
    assert _onhand(db, item_id, main) == 6


# MM-TS-002 ----------------------------------------------------------------------------------------------------


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.country("US")
@pytest.mark.ts("MM-TS-002")
@pytest.mark.br("MM-BR-018")
@pytest.mark.br("MM-BR-102")
@pytest.mark.br("MM-BR-108")
@pytest.mark.br("MM-BR-109")
@pytest.mark.br("MM-BR-113")
@pytest.mark.parametrize("over_receipt_mode", OVER_RECEIPT_MODES, indirect=True)
def test_split_receipt_then_over_receipt_follows_over_receipt_mode(
    api, db, error_lang, over_receipt_mode, mm, vendor, stock_item
):
    item_id = stock_item["id"]
    main = mm.main_warehouse_id
    po = approved_purchase_order(api, vendor["id"], mm.today, item_id, 10, 5)
    po_line_id = po["lines"][0]["id"]

    # 1. The approved PO line can be imported with 10 remaining
    line = _open_line(open_po_lines(api, vendor["id"]), po_line_id)
    assert line is not None
    assert dec(line["remainingQty"]) == 10

    # 2. Receive 4
    expect(
        create_goods_receipt(api, vendor["id"], mm.today, main, [receipt_line(item_id, 4, 5, main, po_line_id)]), 201
    )

    # 3. Partly received
    po = get_purchase_order(api, po["id"])
    assert po["status"] == "RE"
    assert dec(po["lines"][0]["receivedQty"]) == 4

    # 4. Receive 8 (6 remaining) without confirming: refused or asked, in ko and en
    over = [receipt_line(item_id, 8, 5, main, po_line_id)]
    r = create_goods_receipt(error_lang, vendor["id"], mm.today, main, over)
    if over_receipt_mode == "WARN":
        problem = expect_problem(r, 422, "MM-W-102")
        assert problem.get("confirmField") == "confirmOverReceipt"
    else:
        problem = expect_problem(r, 422, "MM-E-102")
        assert problem.get("confirmField") is None
    po_no, seq, remaining = problem["args"]
    assert po_no == po["poNo"]
    assert seq == 1
    assert dec(remaining) == 6
    assert len(_vendor_receipts(api, vendor["id"])) == 1

    # 5. The same with confirmOverReceipt: saved in WARN, still refused in DENY
    r = create_goods_receipt(error_lang, vendor["id"], mm.today, main, over, confirm_over_receipt=True)
    if over_receipt_mode == "WARN":
        expect(r, 201)
    else:
        expect_problem(r, 422, "MM-E-102")

    # 6. and 7. The PO and the importable lines afterwards
    po = get_purchase_order(api, po["id"])
    line = _open_line(open_po_lines(api, vendor["id"]), po_line_id)
    receipts = _vendor_receipts(api, vendor["id"])
    stored = _po_line_db(db, po_line_id)
    if over_receipt_mode == "WARN":
        assert po["status"] == "CL"
        assert dec(po["lines"][0]["receivedQty"]) == 12
        assert line is None
        assert len(receipts) == 2
        assert stored["receipt_qty"] == 12
        assert stored["receipt_qty"] > stored["po_qty"]
    else:
        assert po["status"] == "RE"
        assert dec(po["lines"][0]["receivedQty"]) == 4
        assert line is not None
        assert dec(line["remainingQty"]) == 6
        assert len(receipts) == 1
        assert stored["receipt_qty"] == 4


# MM-TS-003 ----------------------------------------------------------------------------------------------------


def _assert_reversed(moves: list[dict[str, Any]], gr: dict[str, Any], qty: int, today: dt.date) -> None:
    """The receipt's original GR movement is still there, and one opposite movement points to it, dated today."""
    originals = [m for m in moves if m["ref_key"] == gr["grNo"] and m["parent_movement_id"] is None]
    assert len(originals) == 1
    original = originals[0]
    assert original["mov_type"] == "GR"
    assert original["qty"] == qty
    reversals = [m for m in moves if m["parent_movement_id"] == original["id"]]
    assert len(reversals) == 1
    assert reversals[0]["mov_type"] == "GR"
    assert reversals[0]["qty"] == -qty
    assert reversals[0]["document_dt"] == today


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.country("US")
@pytest.mark.ts("MM-TS-003")
@pytest.mark.br("MM-BR-018")
@pytest.mark.br("MM-BR-108")
@pytest.mark.br("MM-BR-109")
@pytest.mark.br("MM-BR-111")
@pytest.mark.br("MM-BR-113")
@pytest.mark.br("MM-BR-116")
@pytest.mark.br("MM-BR-117")
@pytest.mark.br("MM-BR-601")
@pytest.mark.br("MM-BR-606")
@pytest.mark.parametrize("negative_stock_mode", NEGATIVE_STOCK_MODES, indirect=True)
def test_receipt_delete_reverses_stock_and_po_status_and_saved_receipt_locks_vendor_and_date(
    api, db, error_lang, negative_stock_mode, mm, vendor, vendor2, stock_item
):
    item_id = stock_item["id"]
    main = mm.main_warehouse_id
    po = approved_purchase_order(api, vendor["id"], mm.today, item_id, 10, 5)
    po_line_id = po["lines"][0]["id"]
    g1 = expect(
        create_goods_receipt(api, vendor["id"], mm.today, main, [receipt_line(item_id, 6, 5, main, po_line_id)]), 201
    )
    g2 = expect(
        create_goods_receipt(api, vendor["id"], mm.today, main, [receipt_line(item_id, 4, 5, main, po_line_id)]), 201
    )
    assert get_purchase_order(api, po["id"])["status"] == "CL"

    # 1. Delete G2: the receipt movement stays, an opposite movement is added
    expect(delete_goods_receipt(api, g2), 204)
    _assert_reversed(_movements(db, item_id), g2, 4, mm.today)

    # 2. The PO goes back to partly received
    po = get_purchase_order(api, po["id"])
    assert po["status"] == "RE"
    assert dec(po["lines"][0]["receivedQty"]) == 6

    # 3. A partly received PO line can be imported again
    line = _open_line(open_po_lines(api, vendor["id"]), po_line_id)
    assert line is not None
    assert dec(line["remainingQty"]) == 4

    # 4. Delete G1
    expect(delete_goods_receipt(api, g1), 204)
    _assert_reversed(_movements(db, item_id), g1, 6, mm.today)

    # 5. The PO goes back to approved
    po = get_purchase_order(api, po["id"])
    assert po["status"] == "PO"
    assert dec(po["lines"][0]["receivedQty"]) == 0

    # 6. No stock left, the ledger only grew
    assert dec(get_item(api, item_id)["onhandQty"]) == 0
    moves = _movements(db, item_id)
    assert len(moves) == 4
    assert sum(m["qty"] for m in moves) == 0
    assert _onhand(db, item_id) == 0

    # 7. New receipt G3 of 2
    g3 = expect(
        create_goods_receipt(api, vendor["id"], mm.today, main, [receipt_line(item_id, 2, 5, main, po_line_id)]), 201
    )
    stored = _po_line_db(db, po_line_id)
    assert stored["status"] == "RE"
    assert stored["receipt_qty"] == 2

    # 8. The vendor of a saved receipt cannot change
    r = error_lang.put(f"{GOODS_RECEIPTS}/{g3['id']}", json=gr_update_request(g3, vendorId=vendor2["id"]))
    expect_problem(r, 422, "MM-E-116")
    assert _one(db, "SELECT vendor_id FROM mm_goods_receipt WHERE id = %s", g3["id"])["vendor_id"] == vendor["id"]

    # 9. The date of a receipt with lines cannot change
    yesterday = (mm.today - dt.timedelta(days=1)).isoformat()
    r = error_lang.put(f"{GOODS_RECEIPTS}/{g3['id']}", json=gr_update_request(g3, grDt=yesterday))
    expect_problem(r, 422, "MM-E-117")
    assert _one(db, "SELECT gr_dt FROM mm_goods_receipt WHERE id = %s", g3["id"])["gr_dt"] == mm.today
    g3_moves = [m for m in _movements(db, item_id) if m["ref_key"] == g3["grNo"]]
    assert g3_moves
    assert all(m["document_dt"] == mm.today for m in g3_moves)

    # 10. Reference number and remarks can change
    saved = expect(
        api.put(
            f"{GOODS_RECEIPTS}/{g3['id']}",
            json=gr_update_request(g3, refNo="DN-01", remarks=f"{g3['grNo']} remarks changed"),
        ),
        200,
    )
    assert saved["refNo"] == "DN-01"
    assert _one(db, "SELECT ref_no FROM mm_goods_receipt WHERE id = %s", g3["id"])["ref_no"] == "DN-01"
    assert get_goods_receipt(api, g3["id"])["refNo"] == "DN-01"
