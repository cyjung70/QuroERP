"""SD sales flow: sales order -> split shipments (each with its invoice) -> order closed, and a shipment Void with Kit.

Scenarios SD-TS-001 and SD-TS-003 (tester/docs/scenarios/SD/). No country marker: tax code NONE and whole prices give
the same results on a US and a KR test DB. Stock and balances are checked only with SELECT on the test DB; data
changes go through the API. Expected values are the ones the scenario documents give.
"""

from __future__ import annotations

import re
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.data import (
    create_order_shipment,
    create_sales_order,
    dec,
    expect,
    expect_problem,
    get_item,
    get_sales_invoice,
    get_sales_order,
    get_shipment,
    save_set_components,
    void_sales_invoice,
    void_shipment,
)


def _rows(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any]:
    rows = _rows(db, sql, *params)
    assert len(rows) == 1, sql
    return rows[0]


def _shipment_moves(db: psycopg.Connection, ship_no: str) -> list[dict[str, Any]]:
    """Stock movements a shipment posted (ref_key = shipment number), oldest first."""
    return _rows(
        db,
        "SELECT id, item_id, mov_type, qty, prc, ref_seq, parent_movement_id FROM mm_goods_movement"
        " WHERE ref_key = %s ORDER BY id",
        ship_no,
    )


def _item_moves(db: psycopg.Connection, item_id: int) -> list[dict[str, Any]]:
    return _rows(
        db, "SELECT id, mov_type, qty, prc, ref_key FROM mm_goods_movement WHERE item_id = %s ORDER BY id", item_id
    )


def _onhand(db: psycopg.Connection, item_id: int, warehouse_id: int) -> Decimal:
    """On-hand qty of the item in the warehouse over its Location and Lot rows."""
    row = _one(
        db,
        "SELECT coalesce(sum(onhand_qty), 0) AS qty FROM mm_onhand WHERE item_id = %s AND warehouse_id = %s",
        item_id,
        warehouse_id,
    )
    return row["qty"]


def _so_line_db(db: psycopg.Connection, so_line_id: int) -> dict[str, Any]:
    return _one(db, "SELECT so_qty, ship_qty, dn_qty FROM sd_sales_order_line WHERE id = %s", so_line_id)


# SD-TS-001 ----------------------------------------------------------------------------------------------------


@pytest.mark.scenario
@pytest.mark.ts("SD-TS-001")
@pytest.mark.br("SD-BR-005")
@pytest.mark.br("SD-BR-006")
@pytest.mark.br("SD-BR-007")
@pytest.mark.br("SD-BR-012")
@pytest.mark.br("SD-BR-105")
@pytest.mark.br("SD-BR-106")
@pytest.mark.br("SD-BR-108")
@pytest.mark.br("SD-BR-109")
@pytest.mark.br("SD-BR-111")
@pytest.mark.br("SD-BR-135")
@pytest.mark.br("SD-BR-406")
def test_order_split_shipments_bill_at_order_price_and_close_order(api, db, sd, customer, stock_item):
    item_id = stock_item["id"]
    main = sd.main_warehouse_id
    yymm = sd.today.strftime("%y%m")

    # 1. Sales order of two lines of item I at 30
    so = expect(
        create_sales_order(api, customer["id"], sd.today, [(item_id, 10, 30), (item_id, 5, 30)], sd.no_tax_id), 201
    )
    assert re.fullmatch(rf"SO{yymm}\d{{6}}", so["soNo"]), so["soNo"]
    assert so["status"] == "SO"
    assert [dec(line["soAmt"]) for line in so["lines"]] == [300, 150]
    assert dec(so["supplyAmt"]) == 450
    assert dec(so["taxAmt"]) == 0
    assert dec(so["totSoAmt"]) == 450
    line1, line2 = so["lines"]

    # 2. Ship 6 of line 1: the invoice comes with the shipment at the order line price
    h1 = expect(create_order_shipment(api, customer["id"], sd.today, main, [(line1, 6)]), 201)
    assert re.fullmatch(r"SH\d{7}", h1["shipNo"]), h1["shipNo"]
    assert h1["salesInvoiceNo"] is not None
    assert re.fullmatch(r"DN\d{7}", h1["salesInvoiceNo"]), h1["salesInvoiceNo"]
    assert get_shipment(api, h1["id"])["status"] == "BL"
    d1 = get_sales_invoice(api, h1["salesInvoiceId"])
    assert [dec(line["dnPrc"]) for line in d1["lines"]] == [30]
    assert dec(d1["totDnAmt"]) == 180
    assert dec(d1["balAmt"]) == 180
    assert d1["status"] == "OP"
    moves = _shipment_moves(db, h1["shipNo"])
    assert len(moves) == 1
    assert moves[0]["item_id"] == item_id
    assert moves[0]["mov_type"] == "DN"
    assert moves[0]["qty"] == -6
    assert moves[0]["prc"] == 5  # the moving average cost, not the sales price
    stored = _so_line_db(db, line1["id"])
    assert stored["ship_qty"] == 6
    assert stored["dn_qty"] == 6

    # 3. The order is partly shipped
    so = get_sales_order(api, so["id"])
    assert so["status"] == "RE"
    assert [dec(line["shipQty"]) for line in so["lines"]] == [6, 0]

    # 4. Ship the rest: 4 of line 1 and 5 of line 2
    h2 = expect(create_order_shipment(api, customer["id"], sd.today, main, [(line1, 4), (line2, 5)]), 201)
    d2 = get_sales_invoice(api, h2["salesInvoiceId"])
    assert dec(d2["totDnAmt"]) == 270
    assert dec(d2["balAmt"]) == 270
    assert d2["status"] == "OP"
    moves = _shipment_moves(db, h2["shipNo"])
    assert sorted(m["qty"] for m in moves) == [-5, -4]
    assert all(m["mov_type"] == "DN" and m["prc"] == 5 for m in moves)

    # 5. The order is closed
    so = get_sales_order(api, so["id"])
    assert so["status"] == "CL"
    assert [dec(line["shipQty"]) for line in so["lines"]] == [10, 5]

    # 6. On-hand and cost: one movement per shipment line, none from the invoices
    item = get_item(api, item_id)
    assert dec(item["onhandQty"]) == 5
    assert dec(item["mvgCost"]) == 5
    assert _onhand(db, item_id, main) == 5
    issues = [m for m in _item_moves(db, item_id) if m["mov_type"] == "DN"]
    assert len(issues) == 3
    assert {m["ref_key"] for m in issues} == {h1["shipNo"], h2["shipNo"]}


# SD-TS-003 ----------------------------------------------------------------------------------------------------


@pytest.mark.scenario
@pytest.mark.ts("SD-TS-003")
@pytest.mark.br("SD-BR-012")
@pytest.mark.br("SD-BR-105")
@pytest.mark.br("SD-BR-110")
@pytest.mark.br("SD-BR-111")
@pytest.mark.br("SD-BR-112")
@pytest.mark.br("SD-BR-113")
@pytest.mark.br("MM-BR-007")
def test_shipment_void_with_kit_voids_invoice_reverses_stock_and_reopens_order(
    api, db, error_lang, sd, customer, new_item, receive
):
    main = sd.main_warehouse_id
    item_i = new_item("I", "INVENTORY")
    item_j = new_item("J", "INVENTORY")
    kit = new_item("K", "KIT")
    save_set_components(api, kit["itemCd"], [(item_i["itemCd"], 2), (item_j["itemCd"], 1)])
    receive((item_i["id"], 20, 5), (item_j["id"], 10, 3))
    so = expect(
        create_sales_order(api, customer["id"], sd.today, [(item_i["id"], 4, 30), (kit["id"], 2, 100)], sd.no_tax_id),
        201,
    )
    h = expect(
        create_order_shipment(api, customer["id"], sd.today, main, [(so["lines"][0], 4), (so["lines"][1], 2)]), 201
    )
    assert h["salesInvoiceId"] is not None
    assert get_sales_order(api, so["id"])["status"] == "CL"

    # 1. Before the Void: the Kit line issued its components, the Kit itself does not move
    assert dec(get_item(api, item_i["id"])["onhandQty"]) == 12
    assert dec(get_item(api, item_j["id"])["onhandQty"]) == 8
    moves = _shipment_moves(db, h["shipNo"])
    assert sorted(m["qty"] for m in moves if m["item_id"] == item_i["id"]) == [-4, -4]
    assert [m["qty"] for m in moves if m["item_id"] == item_j["id"]] == [-2]
    assert not [m for m in moves if m["item_id"] == kit["id"]]
    assert _item_moves(db, kit["id"]) == []

    # 2. The invoice a shipment made is voided on the shipment, not here
    d = get_sales_invoice(api, h["salesInvoiceId"])
    expect_problem(void_sales_invoice(error_lang, d), 422, "SD-E-113")
    assert _one(db, "SELECT status FROM sd_sales_invoice WHERE id = %s", d["id"])["status"] == d["status"]
    assert len(_shipment_moves(db, h["shipNo"])) == len(moves)

    # 3. Void the shipment
    expect(void_shipment(api, get_shipment(api, h["id"])), 200)
    assert _one(db, "SELECT status FROM sd_shipment WHERE id = %s", h["id"])["status"] == "VO"

    # 4. Its invoice is void with nothing left
    d = get_sales_invoice(api, d["id"])
    assert d["status"] == "VO"
    assert dec(d["totDnAmt"]) == 0
    assert dec(d["balAmt"]) == 0
    assert all(dec(line["dnQty"]) == 0 and dec(line["dnAmt"]) == 0 for line in d["lines"])

    # 5. The order goes back to open, nothing shipped or invoiced
    so = get_sales_order(api, so["id"])
    assert so["status"] == "SO"
    assert [dec(line["shipQty"]) for line in so["lines"]] == [0, 0]
    for line in so["lines"]:
        stored = _so_line_db(db, line["id"])
        assert stored["ship_qty"] == 0
        assert stored["dn_qty"] == 0

    # 6. The components are back in stock: opposite movements cancel the issues item by item
    assert dec(get_item(api, item_i["id"])["onhandQty"]) == 20
    assert dec(get_item(api, item_j["id"])["onhandQty"]) == 10
    assert _onhand(db, item_i["id"], main) == 20
    assert _onhand(db, item_j["id"], main) == 10
    moves = _shipment_moves(db, h["shipNo"])
    for item_id in (item_i["id"], item_j["id"]):
        assert sum(m["qty"] for m in moves if m["item_id"] == item_id) == 0
    assert sorted(m["qty"] for m in moves if m["item_id"] == item_i["id"] and m["qty"] > 0) == [4, 4]
    assert [m["qty"] for m in moves if m["item_id"] == item_j["id"] and m["qty"] > 0] == [2]
    assert not [m for m in moves if m["item_id"] == kit["id"]]
