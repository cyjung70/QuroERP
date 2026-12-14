"""MM Location and Pallet: Location '*' by default, LT moves, the FIFO suggestion, Pallet create, split, merge and
shipment, and the Pallet label.

Scenario MM-TS-024 (tester/docs/scenarios/MM/). The negative stock mode is DENY and the test is serial because it
changes the inventory setting. Every document is dated today: Lot numbers are today's yymmdd-nnn and Pallet numbers
carry today's yymm. Data changes go through the API; on-hand per (item, warehouse, Location, Lot), Pallets, Pallet
events, stock movements and label prints are only read with SELECT. Error steps run under error_lang, so the test runs
once in ko and once in en and judges by the error code.
"""

from __future__ import annotations

import io
import re
import uuid
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from pypdf import PdfReader

from quro_tester.api import ApiClient
from quro_tester.data import (
    SHIPMENTS,
    create_goods_receipt,
    create_item,
    create_stock_item,
    dec,
    expect,
    expect_problem,
    num,
    receipt_line,
)
from quro_tester.datamatrix import read_datamatrix
from quro_tester.pdf import page_texts

WAREHOUSES = "/api/mm/warehouses"
LOCATIONS = "/api/mm/locations"
STOCK_TRANSFERS = "/api/mm/stock-transfers"
STOCK_SUGGESTIONS = "/api/mm/stock-suggestions"
PALLETS = "/api/mm/pallets"
LABEL_PRINTS = "/api/mm/label-prints"

SYSTEM_LOCATION = "*"
GR_PRICE = 5
SHIP_PRICE = 20
PALLET_QTY = 4
FIRST_GR_QTY = 10  # Pallets 4, 4, 2
SECOND_GR_QTY = 6
SUGGEST_QTY = 8
SPLIT_QTY = 1


def _warehouse(api: ApiClient, run_id: str) -> dict[str, Any]:
    """A new warehouse W: the code carries the run ID and a random part (10 characters at most, MM-BR-701).

    The test runs once per error language, so the plain W{run_id} of the scenario would be taken by the second run.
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


def _locations(api: ApiClient, warehouse_id: int) -> list[dict[str, Any]]:
    return expect(api.get(LOCATIONS, params={"warehouseId": warehouse_id, "includeInactive": True}), 200)


def _location_row(warehouse_id: int, code: str) -> dict[str, Any]:
    return {
        "id": None,
        "warehouseId": warehouse_id,
        "locationCode": code,
        "locationName": None,
        "useYn": None,
        "remarks": None,
        "updatedAt": None,
    }


def _pallet(api: ApiClient, pallet_id: int) -> dict[str, Any]:
    return expect(api.get(f"{PALLETS}/{pallet_id}"), 200)


def _receipt(
    api: ApiClient,
    mm: Any,
    vendor: dict[str, Any],
    warehouse_id: int,
    item_id: int,
    qty: int,
    location_id: int,
    **line: Any,
) -> Any:
    request_line = receipt_line(item_id, qty, GR_PRICE, warehouse_id)
    request_line["locationId"] = location_id
    request_line.update(line)
    return create_goods_receipt(api, vendor["id"], mm.today, warehouse_id, [request_line])


def _transfer(api: ApiClient, mm: Any, warehouse_id: int, line: dict[str, Any]) -> Any:
    request = {
        "movType": "LT",
        "transferDt": mm.today.isoformat(),
        "fromWarehouseId": warehouse_id,
        "toWarehouseId": warehouse_id,
        "remarks": None,
        "lines": [line],
    }
    return api.post(STOCK_TRANSFERS, json=request)


def _shipment(api: ApiClient, mm: Any, customer: dict[str, Any], warehouse_id: int, line: dict[str, Any]) -> Any:
    request_line = {"warehouseId": warehouse_id, "shipPrc": num(SHIP_PRICE), "taxCodeId": mm.no_tax_id}
    request_line.update(line)
    request = {
        "customerId": customer["id"],
        "shipDt": mm.today.isoformat(),
        "warehouseId": warehouse_id,
        "lines": [request_line],
    }
    return api.post(SHIPMENTS, json=request)


# DB reads (SELECT only) ------------------------------------------------------------------------------------------


def _onhand(db: psycopg.Connection, item_id: int, warehouse_id: int, location: str, lot_no: str) -> Decimal:
    """mm_onhand of the key (item, warehouse, Location, Lot) (MM-BR-714); 0 when the key has no row."""
    with db.cursor() as cur:
        cur.execute(
            "SELECT o.onhand_qty FROM mm_onhand o"
            " JOIN bc_location c ON c.id = o.location_id JOIN mm_lot l ON l.id = o.lot_id"
            " WHERE o.item_id = %s AND o.warehouse_id = %s AND c.location_code = %s AND l.lot_no = %s",
            (item_id, warehouse_id, location, lot_no),
        )
        row = cur.fetchone()
    return Decimal(0) if row is None else dec(row[0])


def _scalar(db: psycopg.Connection, sql: str, *args: Any) -> Any:
    with db.cursor() as cur:
        cur.execute(sql, args)
        return cur.fetchone()[0]


def _movement_count(db: psycopg.Connection, item_id: int) -> int:
    return _scalar(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s", item_id)


def _pallet_rows(db: psycopg.Connection, item_id: int) -> list[tuple[str, Decimal, str]]:
    with db.cursor() as cur:
        cur.execute("SELECT pallet_no, qty, status FROM mm_pallet WHERE item_id = %s ORDER BY pallet_no", (item_id,))
        return [(no, dec(qty), status) for no, qty, status in cur.fetchall()]


def _transfer_movements(db: psycopg.Connection, transfer_no: str) -> list[tuple[str, str, Decimal, Decimal]]:
    """(mov type, Location code, qty, amount) of the movements a transfer made, outgoing first."""
    with db.cursor() as cur:
        cur.execute(
            "SELECT m.mov_type, c.location_code, m.qty, m.amount FROM mm_goods_movement m"
            " JOIN bc_location c ON c.id = m.location_id WHERE m.ref_key = %s ORDER BY m.qty, m.id",
            (transfer_no,),
        )
        return [(t, loc, dec(q), dec(a)) for t, loc, q, a in cur.fetchall()]


def _split_merge_events(db: psycopg.Connection, pallet_id: int) -> list[tuple[str, Decimal, int | None]]:
    with db.cursor() as cur:
        cur.execute(
            "SELECT event_type, qty, related_pallet_id FROM mm_pallet_event"
            " WHERE pallet_id = %s AND event_type IN ('SPLIT', 'MERGE') ORDER BY id",
            (pallet_id,),
        )
        return [(t, dec(q), r) for t, q, r in cur.fetchall()]


# MM-TS-024 -------------------------------------------------------------------------------------------------------


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("MM-TS-024")
@pytest.mark.br("MM-BR-712")
@pytest.mark.br("MM-BR-713")
@pytest.mark.br("MM-BR-714")
@pytest.mark.br("MM-BR-715")
@pytest.mark.br("MM-BR-716")
@pytest.mark.br("MM-BR-717")
@pytest.mark.br("MM-BR-910")
@pytest.mark.br("MM-BR-911")
@pytest.mark.br("MM-BR-912")
@pytest.mark.br("MM-BR-913")
@pytest.mark.br("MM-BR-914")
@pytest.mark.br("MM-BR-915")
@pytest.mark.br("MM-BR-916")
@pytest.mark.br("MM-BR-918")
@pytest.mark.br("MM-BR-919")
@pytest.mark.parametrize("negative_stock_mode", ["DENY"], indirect=True)
def test_location_pallet_flow_moves_splits_merges_ships_and_prints_pallet_label(
    api, db, error_lang, negative_stock_mode, run_id, mm, data_key, vendor, customer, base_codes
):
    item_class = base_codes["ITEM_CLASS"][0]
    yymmdd = mm.today.strftime("%y%m%d")
    lot1, lot2 = f"{yymmdd}-001", f"{yymmdd}-002"
    pallet_no = re.compile(rf"PL{mm.today.strftime('%y%m')}\d{{6}}")

    # Prepared data: warehouse W, P with Lot and Location management, Q with neither
    w = _warehouse(api, run_id)["id"]
    p = create_item(api, f"{data_key}P", item_class, "INVENTORY", lot_managed=True, locationManaged=True)
    q = create_stock_item(api, f"{data_key}Q", item_class)
    assert (p["lotManaged"], p["locationManaged"], q["lotManaged"], q["locationManaged"]) == (True, True, False, False)

    # 1. A new warehouse has its system Location '*' only (MM-BR-712)
    locations = _locations(api, w)
    assert [(x["locationCode"], x["isSystem"]) for x in locations] == [(SYSTEM_LOCATION, True)]

    # 2. Add A-01 and a-02: the code is saved in capitals
    added = [_location_row(w, "A-01"), _location_row(w, "a-02")]
    saved = expect(api.post(f"{LOCATIONS}/batch", json={"added": added, "updated": [], "deleted": []}), 200)
    codes = {x["locationCode"]: x for x in saved if x["warehouseId"] == w}
    assert set(codes) == {SYSTEM_LOCATION, "A-01", "A-02"}
    a01, a02 = codes["A-01"]["id"], codes["A-02"]["id"]
    assert _scalar(db, "SELECT count(*) FROM bc_location WHERE warehouse_id = %s", w) == 3
    assert _scalar(db, "SELECT location_code FROM bc_location WHERE id = %s", a02) == "A-02"

    # 3. Receive P 10 to A-01 in Pallets of 4: three Pallets 4, 4, 2 numbered PL + yymm + 6 digits (MM-BR-910)
    gr = expect(_receipt(api, mm, vendor, w, p["id"], FIRST_GR_QTY, a01, palletQty=PALLET_QTY), 201)
    gr_line = gr["lines"][0]
    assert (gr_line["lotNo"], gr_line["locationCode"]) == (lot1, "A-01")
    nos = gr_line["palletNos"]
    assert len(nos) == 3
    assert all(pallet_no.fullmatch(no) for no in nos), nos
    assert nos == sorted(nos)
    by_no = {x["palletNo"]: x for x in expect(api.get(PALLETS, params={"itemId": p["id"], "warehouseId": w}), 200)}
    first, second, third = (by_no[no] for no in nos)
    assert [(dec(x["qty"]), x["status"], x["lotNo"], x["locationCode"]) for x in (first, second, third)] == [
        (Decimal(4), "ACTIVE", lot1, "A-01"),
        (Decimal(4), "ACTIVE", lot1, "A-01"),
        (Decimal(2), "ACTIVE", lot1, "A-01"),
    ]
    assert _onhand(db, p["id"], w, "A-01", lot1) == FIRST_GR_QTY
    assert _pallet_rows(db, p["id"]) == [(nos[0], 4, "ACTIVE"), (nos[1], 4, "ACTIVE"), (nos[2], 2, "ACTIVE")]

    # 4. An item without Location management takes '*' only (MM-BR-713): no receipt
    expect_problem(_receipt(error_lang, mm, vendor, w, q["id"], 5, a01), 422, "MM-E-713")
    assert _movement_count(db, q["id"]) == 0

    # 5. Receive P 6 to A-02: today's second Lot
    gr2 = expect(_receipt(api, mm, vendor, w, p["id"], SECOND_GR_QTY, a02), 201)
    assert gr2["lines"][0]["lotNo"] == lot2
    assert _onhand(db, p["id"], w, "A-02", lot2) == SECOND_GR_QTY

    # 6. An LT move to the same Location is refused (MM-BR-715): no movement
    moves_before = _movement_count(db, p["id"])
    same = {"itemId": p["id"], "qty": 2, "lotNo": lot1, "fromLocationId": a01, "toLocationId": a01}
    expect_problem(_transfer(error_lang, mm, w, same), 422, "MM-E-715")
    assert _movement_count(db, p["id"]) == moves_before

    # 7. Move the first Pallet whole from A-01 to A-02 (MM-BR-912): two LT movements of the same amount
    pallet_move = {
        "itemId": p["id"],
        "qty": num(first["qty"]),
        "lotNo": lot1,
        "fromLocationId": a01,
        "toLocationId": a02,
        "palletId": first["id"],
    }
    transfer = expect(_transfer(api, mm, w, pallet_move), 201)
    assert transfer["header"]["movType"] == "LT"
    movements = _transfer_movements(db, transfer["header"]["transferNo"])
    assert [(t, loc, qty) for t, loc, qty, _ in movements] == [("LT", "A-01", -4), ("LT", "A-02", 4)]
    assert movements[0][3] == -movements[1][3]
    assert _pallet(api, first["id"])["locationCode"] == "A-02"
    assert _onhand(db, p["id"], w, "A-01", lot1) == 6
    assert _onhand(db, p["id"], w, "A-02", lot1) == 4

    # 8. FIFO suggestion of 8: Lot D-001 is all on Pallets, so only D-002 on A-02 6 and 2 short (MM-BR-716, MM-BR-916)
    suggestion = expect(
        api.get(
            STOCK_SUGGESTIONS,
            params={"itemId": p["id"], "warehouseId": w, "qty": SUGGEST_QTY, "date": mm.today.isoformat()},
        ),
        200,
    )
    assert [(x["locationCode"], x["lotNo"], dec(x["qty"])) for x in suggestion["lines"]] == [("A-02", lot2, 6)]
    assert dec(suggestion["shortQty"]) == 2

    # 9. Split 1 off the second Pallet: a new Pallet with the parent, no stock movement (MM-BR-914)
    moves_before = _movement_count(db, p["id"])
    second = _pallet(api, second["id"])
    split = expect(
        api.post(f"{PALLETS}/{second['id']}/split", json={"qty": SPLIT_QTY, "updatedAt": second["updatedAt"]}), 201
    )
    assert pallet_no.fullmatch(split["palletNo"]), split["palletNo"]
    child = _pallet(api, split["palletId"])
    assert (dec(child["qty"]), child["parentPalletNo"], child["status"]) == (SPLIT_QTY, second["palletNo"], "ACTIVE")
    assert (child["lotNo"], child["locationCode"]) == (lot1, "A-01")
    assert dec(_pallet(api, second["id"])["qty"]) == 3
    assert _scalar(db, "SELECT parent_pallet_id FROM mm_pallet WHERE id = %s", child["id"]) == second["id"]
    assert _movement_count(db, p["id"]) == moves_before

    # 10. Merge the new Pallet back into the second: the source is CLOSED at 0, the target 4 (MM-BR-915, MM-BR-916)
    merged = expect(
        api.post(f"{PALLETS}/merge", json={"targetPalletId": second["id"], "sourcePalletIds": [child["id"]]}), 200
    )
    assert (merged["id"], dec(merged["qty"]), merged["status"]) == (second["id"], 4, "ACTIVE")
    child = _pallet(api, child["id"])
    assert (dec(child["qty"]), child["status"]) == (0, "CLOSED")
    assert _split_merge_events(db, child["id"]) == [
        ("SPLIT", SPLIT_QTY, second["id"]),
        ("MERGE", -SPLIT_QTY, second["id"]),
    ]
    assert _split_merge_events(db, second["id"]) == [
        ("SPLIT", -SPLIT_QTY, child["id"]),
        ("MERGE", SPLIT_QTY, child["id"]),
    ]
    assert _movement_count(db, p["id"]) == moves_before

    # 11. Pallets on different Locations do not merge (MM-BR-915): nothing changes
    pallets_before = _pallet_rows(db, p["id"])
    expect_problem(
        error_lang.post(f"{PALLETS}/merge", json={"targetPalletId": third["id"], "sourcePalletIds": [first["id"]]}),
        422,
        "MM-E-915",
    )
    assert _pallet_rows(db, p["id"]) == pallets_before

    # 12. Ship the second Pallet whole: the line takes the Pallet's item, Lot and Location, qty 4 (MM-BR-913)
    shipment = expect(
        _shipment(api, mm, customer, w, {"itemId": p["id"], "shipQty": num(PALLET_QTY), "palletId": second["id"]}), 201
    )
    ship_line = shipment["lines"][0]
    assert (ship_line["itemId"], ship_line["lotNo"], ship_line["locationCode"], dec(ship_line["shipQty"])) == (
        p["id"],
        lot1,
        "A-01",
        PALLET_QTY,
    )
    assert ship_line["palletNo"] == second["palletNo"]
    assert _scalar(db, "SELECT status FROM mm_pallet WHERE id = %s", second["id"]) == "CLOSED"
    assert _onhand(db, p["id"], w, "A-01", lot1) == 2

    # 13. A line that is not a Pallet cannot take the 2 on A-01 D-001: the third Pallet holds all of it (MM-BR-916)
    ship_lines_before = _scalar(db, "SELECT count(*) FROM sd_shipment_line WHERE item_id = %s", p["id"])
    loose = {"itemId": p["id"], "shipQty": 2, "lotNo": lot1, "locationId": a01}
    expect_problem(_shipment(error_lang, mm, customer, w, loose), 422, "MM-E-916")
    assert _scalar(db, "SELECT count(*) FROM sd_shipment_line WHERE item_id = %s", p["id"]) == ship_lines_before
    assert _onhand(db, p["id"], w, "A-01", lot1) == 2

    # 14. A-02 has stock, so it cannot be set not in use (MM-BR-717): nothing changes
    row = next(x for x in _locations(api, w) if x["id"] == a02)
    off = {
        "id": a02,
        "warehouseId": w,
        "locationCode": row["locationCode"],
        "locationName": row["locationName"],
        "useYn": False,
        "remarks": row["remarks"],
        "updatedAt": row["updatedAt"],
    }
    expect_problem(
        error_lang.post(f"{LOCATIONS}/batch", json={"added": [], "updated": [off], "deleted": []}), 422, "MM-E-717"
    )
    assert _scalar(db, "SELECT use_yn FROM bc_location WHERE id = %s", a02) is True

    # 15. Print the third Pallet as PDF: label page, then DataMatrix page (MM-BR-918); one history row (MM-BR-919)
    request = {"labelType": "PALLET", "targets": [{"id": third["id"], "copies": 1}], "outputKind": "PDF"}
    r = api.post(LABEL_PRINTS, json=request)
    assert r.status_code == 200, r.status_code
    assert r.headers["content-type"].startswith("application/pdf")
    pages = PdfReader(io.BytesIO(r.content)).pages
    texts = page_texts(r.content)
    assert len(pages) == 2
    for value in (third["palletNo"], p["itemCd"], lot1):
        assert value in texts[0], value
    assert third["palletNo"] not in texts[1]  # the second page is the DataMatrix label only
    assert read_datamatrix(pages[1]) == f"PL|{third['palletNo']}|{p['itemCd']}|{lot1}|2|"  # no expiry: empty value
    printed = _scalar(
        db, "SELECT count(*) FROM mm_label_print WHERE label_type = 'PALLET' AND ref_id = %s", third["id"]
    )
    assert printed == 1
