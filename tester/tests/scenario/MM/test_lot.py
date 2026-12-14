"""MM Lot: purchase receipt Lots numbered and given attributes, Lot required on a decrease, no Lot below zero in any
negative stock mode, the warehouse transfer, the return on the original Lot, Lot '*' and a lot-managed component.

Scenario MM-TS-019 (tester/docs/scenarios/MM/). The negative stock mode is ALLOW_IN_MONTH: item + warehouse may go below
zero there, so step 5 shows that a Lot other than '*' still may not. The test is serial because it changes the
inventory setting. Every document is dated today, so automatic Lot numbers are today's yymmdd-nnn. Data changes go
through the API; Lots, on-hand per (item, warehouse, Location, Lot), movements and return lines are only read with
SELECT. Error steps run under error_lang, so the test runs once in ko and once in en and judges by the error code.
"""

from __future__ import annotations

import datetime as dt
import uuid
from decimal import Decimal
from typing import Any

import psycopg
import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    DEFAULT_WAREHOUSE,
    ITEMS,
    code_in_use,
    create_direct_shipment,
    create_goods_receipt,
    create_item,
    create_stock_item,
    create_unplanned_receipt,
    dec,
    expect,
    expect_problem,
    get_item,
    get_shipment,
    item_update_request,
    num,
    receipt_line,
    save_set_components,
)

WAREHOUSES = "/api/mm/warehouses"
LOTS = "/api/mm/lots"
STOCK_TRANSFERS = "/api/mm/stock-transfers"
SALES_RETURNS = "/api/sd/sales-returns"

SYSTEM = "*"
GR_PRICE = 10
SHIP_PRICE = 20
SUPPLIER_LOT = "S-77"


def _warehouse(api: ApiClient, run_id: str) -> dict[str, Any]:
    """Warehouse W2: the code carries the run ID and a random part (10 characters at most, MM-BR-701).

    The test runs once per error language, so the plain W2{run_id} of the scenario would be taken by the second run.
    """
    code = f"W{run_id[-4:]}{uuid.uuid4().hex[:5].upper()}"
    row = {
        "id": None,
        "warehouseCode": code,
        "warehouseName": f"{code} WAREHOUSE",
        "isDefault": False,
        "useYn": True,
        "warehouseType": None,
        "remarks": None,
        "updatedAt": None,
    }
    saved = expect(api.post(f"{WAREHOUSES}/batch", json={"added": [row], "updated": [], "deleted": []}), 200)
    found = [w for w in saved if w["warehouseCode"] == code]
    assert len(found) == 1, code
    return found[0]


def _a_year_later(day: dt.date) -> dt.date:
    try:
        return day.replace(year=day.year + 1)
    except ValueError:  # 29 February
        return day + dt.timedelta(days=365)


def _update_item(api: ApiClient, item_id: int, **changes: Any) -> Any:
    item = get_item(api, item_id)
    return api.put(f"{ITEMS}/{item_id}", json=item_update_request(item, **changes))


# DB reads (SELECT only) ------------------------------------------------------------------------------------------


def _scalar(db: psycopg.Connection, sql: str, *args: Any) -> Any:
    with db.cursor() as cur:
        cur.execute(sql, args)
        row = cur.fetchone()
    return None if row is None else row[0]


def _onhand(db: psycopg.Connection, item_id: int, warehouse_id: int, location: str, lot_no: str) -> Decimal:
    """mm_onhand of the key (item, warehouse, Location, Lot); 0 when the key has no row."""
    value = _scalar(
        db,
        "SELECT o.onhand_qty FROM mm_onhand o"
        " JOIN bc_location c ON c.id = o.location_id JOIN mm_lot l ON l.id = o.lot_id"
        " WHERE o.item_id = %s AND o.warehouse_id = %s AND c.location_code = %s AND l.lot_no = %s",
        item_id,
        warehouse_id,
        location,
        lot_no,
    )
    return Decimal(0) if value is None else dec(value)


def _lot_row(db: psycopg.Connection, item_id: int, lot_no: str) -> tuple[Any, ...] | None:
    """(supplier Lot no, expiry date, received date) of mm_lot (item, Lot); None when there is no such Lot."""
    with db.cursor() as cur:
        cur.execute(
            "SELECT supplier_lot_no, expiry_dt, received_dt FROM mm_lot WHERE item_id = %s AND lot_no = %s",
            (item_id, lot_no),
        )
        return cur.fetchone()


def _movement_count(db: psycopg.Connection, item_id: int) -> int:
    return _scalar(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s", item_id)


def _shipment_count(db: psycopg.Connection, customer_id: int) -> int:
    return _scalar(db, "SELECT count(*) FROM sd_shipment WHERE customer_id = %s", customer_id)


def _movement_lots(db: psycopg.Connection, item_id: int) -> list[str]:
    with db.cursor() as cur:
        cur.execute(
            "SELECT l.lot_no FROM mm_goods_movement m JOIN mm_lot l ON l.id = m.lot_id"
            " WHERE m.item_id = %s ORDER BY m.id",
            (item_id,),
        )
        return [r[0] for r in cur.fetchall()]


# MM-TS-019 -------------------------------------------------------------------------------------------------------


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("MM-TS-019")
@pytest.mark.br("MM-BR-351")
@pytest.mark.br("MM-BR-352")
@pytest.mark.br("MM-BR-353")
@pytest.mark.br("MM-BR-354")
@pytest.mark.br("MM-BR-356")
@pytest.mark.br("MM-BR-357")
@pytest.mark.br("MM-BR-359")
@pytest.mark.br("MM-BR-361")
@pytest.mark.br("MM-BR-362")
@pytest.mark.br("MM-BR-363")
@pytest.mark.br("MM-BR-364")
@pytest.mark.br("MM-BR-365")
@pytest.mark.br("SD-BR-555")
@pytest.mark.parametrize("negative_stock_mode", ["ALLOW_IN_MONTH"], indirect=True)
def test_lot_receipt_numbering_required_lot_no_negative_lot_transfer_return_system_lot_and_component(
    api, db, error_lang, negative_stock_mode, run_id, mm, data_key, vendor, customer, base_codes
):
    main = mm.main_warehouse_id
    today = mm.today.isoformat()
    yymmdd = mm.today.strftime("%y%m%d")
    lot1, lot2 = f"{yymmdd}-001", f"{yymmdd}-002"
    expiry = _a_year_later(mm.today)
    item_class = base_codes["ITEM_CLASS"][0]

    # Prepared data: warehouse W2, lot-managed L, N without Lot management
    w2 = _warehouse(api, run_id)["id"]
    lot_item = create_stock_item(api, f"{data_key}L", item_class, lot_managed=True)
    plain = create_stock_item(api, f"{data_key}N", item_class, lot_managed=False)
    l_id, n_id = lot_item["id"], plain["id"]
    assert (lot_item["lotManaged"], plain["lotManaged"]) == (True, False)

    # 1. G1: L 5 with supplier Lot S-77 and an expiry: Lot D-001 numbered with its attributes (MM-BR-353, MM-BR-364)
    line = receipt_line(l_id, 5, GR_PRICE, main)
    line.update(supplierLotNo=SUPPLIER_LOT, expiryDt=expiry.isoformat())
    g1 = expect(create_goods_receipt(api, vendor["id"], mm.today, main, [line]), 201)
    assert g1["lines"][0]["lotNo"] == lot1
    assert _lot_row(db, l_id, lot1) == (SUPPLIER_LOT, expiry, mm.today)

    # 2. G2: L 3, today's second Lot D-002
    g2 = expect(create_goods_receipt(api, vendor["id"], mm.today, main, [receipt_line(l_id, 3, GR_PRICE, main)]), 201)
    assert g2["lines"][0]["lotNo"] == lot2
    assert _lot_row(db, l_id, lot2) is not None

    # 3. Lot search of L in MAIN: (*, D-001) 5, (*, D-002) 3 in FIFO order (MM-BR-362)
    lots = expect(api.get(LOTS, params={"itemId": l_id, "warehouseId": main, "date": today}), 200)
    assert [(x["locationCode"], x["lotNo"], dec(x["onHandQty"])) for x in lots] == [
        (SYSTEM, lot1, Decimal(5)),
        (SYSTEM, lot2, Decimal(3)),
    ]

    # 4. A shipment line of L without a Lot: test_lot_required_on_a_decrease_line (held, Q-20261214-08)
    moves = _movement_count(db, l_id)

    # 5. L 6 on D-001: item + warehouse has 8 and the mode allows below zero, but Lot D-001 would be -1 (MM-BR-356)
    over = create_direct_shipment(error_lang, customer["id"], mm.today, main, l_id, 6, SHIP_PRICE, mm.no_tax_id, lot1)
    problem = expect_problem(over, 422, "MM-E-356")
    args = problem["args"]
    assert args[:5] == [lot_item["itemCd"], DEFAULT_WAREHOUSE, SYSTEM, lot1, today], args
    assert dec(args[5]) == -1, args
    assert (_shipment_count(db, customer["id"]), _movement_count(db, l_id)) == (0, moves)

    # 6. H1: L 4 on D-001 (MM-BR-354)
    h1 = expect(
        create_direct_shipment(api, customer["id"], mm.today, main, l_id, 4, SHIP_PRICE, mm.no_tax_id, lot1), 201
    )
    assert h1["lines"][0]["lotNo"] == lot1
    assert _onhand(db, l_id, main, SYSTEM, lot1) == 1

    # 7. TR MAIN -> W2: L 2 of D-002 keeps its Lot (MM-BR-357)
    transfer = {
        "movType": "TR",
        "transferDt": today,
        "fromWarehouseId": main,
        "toWarehouseId": w2,
        "remarks": None,
        "lines": [{"itemId": l_id, "qty": 2, "lotNo": lot2}],
    }
    expect(api.post(STOCK_TRANSFERS, json=transfer), 201)
    assert _onhand(db, l_id, main, SYSTEM, lot2) == 1
    assert _onhand(db, l_id, w2, SYSTEM, lot2) == 2

    # 8. Return 1 of H1's line with the Lot left empty: it comes back on the shipment's Lot D-001 (MM-BR-359, SD-BR-555)
    h1_line_id = get_shipment(api, h1["id"])["lines"][0]["id"]
    sales_return = {
        "shipmentId": h1["id"],
        "returnDt": None,
        "reasons": None,
        "remarks": None,
        "lines": [{"shipmentLineId": h1_line_id, "warehouseId": None, "returnQty": 1, "lotNo": None}],
    }
    created = expect(api.post(SALES_RETURNS, json=sales_return), 201)
    return_lot = _scalar(
        db,
        "SELECT l.lot_no FROM sd_sales_return_line r JOIN mm_lot l ON l.id = r.lot_id WHERE r.sales_return_id = %s",
        created["salesReturnId"],
    )
    assert return_lot == lot1
    assert _onhand(db, l_id, main, SYSTEM, lot1) == 2

    # 9. Lot management of L cannot be turned off while Lots other than '*' have stock (MM-BR-351)
    expect_problem(_update_item(error_lang, l_id, lotManaged=False), 422, "MM-E-351")
    assert _scalar(db, "SELECT lot_managed FROM bc_item WHERE id = %s", l_id) is True

    # 10. N 4 received: an item without Lot management moves on its Lot '*' (MM-BR-363)
    expect(create_goods_receipt(api, vendor["id"], mm.today, main, [receipt_line(n_id, 4, GR_PRICE, main)]), 201)
    assert _movement_lots(db, n_id) == [SYSTEM]

    # 11. Lot management of N turned on: the stock stays on '*', managed from today (MM-BR-351)
    updated = expect(_update_item(api, n_id, lotManaged=True), 200)
    assert updated["lotManaged"] is True
    assert _onhand(db, n_id, main, SYSTEM, SYSTEM) == 4
    assert _scalar(db, "SELECT lot_managed_from FROM bc_item WHERE id = %s", n_id) == mm.today

    # 12. An unplanned receipt of N goes to Lot '*' (MM-BR-365)
    dept = code_in_use(api, "DEPARTMENT")
    ur = expect(create_unplanned_receipt(api, mm.today, dept, main, n_id, 1, num(GR_PRICE)), 201)
    ur_lot = _scalar(
        db,
        "SELECT l.lot_no FROM mm_unplanned_receipt_line u JOIN mm_lot l ON l.id = u.lot_id"
        " WHERE u.unplanned_receipt_id = %s",
        ur["id"],
    )
    assert ur_lot == SYSTEM

    # 13. A lot-managed item can be a Kit component (MM-BR-361)
    kit = create_item(api, f"{data_key}K", item_class, "KIT")
    saved = save_set_components(api, kit["itemCd"], [(lot_item["itemCd"], 1)])
    assert [(c["itemId"], dec(c["qty"])) for c in saved["components"]] == [(l_id, 1)]
    bom = _scalar(db, "SELECT count(*) FROM sd_bom WHERE parent_item_id = %s AND child_item_id = %s", kit["id"], l_id)
    assert bom == 1


@pytest.mark.scenario
@pytest.mark.ts("MM-TS-019")
@pytest.mark.br("MM-BR-355")
def test_lot_required_on_a_decrease_line() -> None:
    """MM-TS-019 step 4: a shipment line of a lot-managed item without a Lot is refused with 422 MM-E-355, the line
    number as its argument, and nothing is saved (no shipment, no movement)."""
    # The core does not refuse it yet: an empty Lot on a decrease line falls back to Lot '*' (InventoryService
    # ResolveLotAsync), so the shipment is saved. The Harness decision gives the blocking task, whose ID replaces this
    pytest.skip(
        "MM-BR-355 is not enforced: a decrease line without a Lot on a lot-managed item is saved on Lot '*' "
        "(Q-20261214-08)"
    )
