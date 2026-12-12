"""MM Lot trace: forward and backward, across a Set Lot and its component Lots, and the Excel of the same rows.

Scenario MM-TS-025 (tester/docs/scenarios/MM/). Every document is dated today and stays within on-hand, so the negative
stock mode does not matter. Data changes go through the API; mm_lot_link is only read with SELECT.
"""

from __future__ import annotations

import datetime as dt
import io
from dataclasses import dataclass
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from openpyxl import load_workbook

from quro_tester.api import ApiClient
from quro_tester.data import (
    DEFAULT_WAREHOUSE,
    create_customer,
    create_direct_shipment,
    create_goods_receipt,
    create_stock_item,
    create_vendor,
    dec,
    expect,
    num,
    receipt_line,
)

SET_ITEMS = "/api/bc/set-items"
ASSEMBLIES = "/api/sd/assemblies"
STOCK_SUGGESTIONS = "/api/mm/stock-suggestions"
SALES_INVOICES = "/api/sd/sales-invoices"
LOT_TRACE = "/api/mm/lot-trace"

SHIP_AND_BILL = "SHIP_AND_BILL"
GR_PRICE = 5
SHIP_PRICE = 20
COMPONENT_QTY = 2
SET_QTY = 3


@dataclass(frozen=True)
class LotFlow:
    """What the prepared data made: parties, items, Lots and the documents that moved them."""

    v1: dict[str, Any]
    v2: dict[str, Any]
    c1: dict[str, Any]
    c2: dict[str, Any]
    r: dict[str, Any]
    t: dict[str, Any]
    gr1: dict[str, Any]
    lot1: str
    lot2: str
    assembly_no: str
    set_lot: str
    ship1: dict[str, Any]
    ship2: dict[str, Any]
    c2_invoice_line_id: int


def _receive(api: ApiClient, mm: Any, vendor: dict[str, Any], item_id: int, qty: int) -> dict[str, Any]:
    main = mm.main_warehouse_id
    line = receipt_line(item_id, qty, GR_PRICE, main)
    return expect(create_goods_receipt(api, vendor["id"], mm.today, main, [line]), 201)


def _ship(api: ApiClient, mm: Any, customer: dict[str, Any], item_id: int, qty: int, lot_no: str) -> dict[str, Any]:
    shipment = expect(
        create_direct_shipment(
            api, customer["id"], mm.today, mm.main_warehouse_id, item_id, qty, SHIP_PRICE, mm.no_tax_id, lot_no
        ),
        201,
    )
    assert shipment["lines"][0]["lotNo"] == lot_no
    assert shipment["salesInvoiceId"] is not None  # SHIP_AND_BILL: the shipment made its invoice (SD-BR-167)
    return shipment


@pytest.fixture
def flow(api: ApiClient, mm: Any, data_key: str, base_codes: dict[str, list[str]]) -> LotFlow:
    """Prepared data of MM-TS-025, keys starting with run_id (tester/AGENTS.md §5.6)."""
    main = mm.main_warehouse_id
    yymmdd = mm.today.strftime("%y%m%d")
    item_class = base_codes["ITEM_CLASS"][0]

    # 1. Vendors V1 and V2, customers C1 and C2 whose shipments bill at once
    v1 = create_vendor(api, f"{data_key}V1", mm.no_tax_id)
    v2 = create_vendor(api, f"{data_key}V2", mm.no_tax_id)
    c1 = create_customer(api, f"{data_key}C1", mm.no_tax_id, billingFlow=SHIP_AND_BILL)
    c2 = create_customer(api, f"{data_key}C2", mm.no_tax_id, billingFlow=SHIP_AND_BILL)

    # 2. Lot-managed stock item R, lot-managed Set T made of 2 R
    r = create_stock_item(api, f"{data_key}R", item_class, lot_managed=True)
    t = create_stock_item(api, f"{data_key}T", item_class, item_type="SET", lot_managed=True)
    composition = {
        "added": [{"id": None, "itemCd": r["itemCd"], "qty": COMPONENT_QTY, "updatedAt": None}],
        "updated": [],
        "deleted": [],
    }
    saved = expect(api.post(f"{SET_ITEMS}/batch", params={"itemCd": t["itemCd"]}, json=composition), 200)
    assert [(c["itemId"], dec(c["qty"])) for c in saved["components"]] == [(r["id"], COMPONENT_QTY)]

    # 3. Receipts of R: V1 gets Lot D-001, V2 Lot D-002 (MM-BR-353)
    gr1 = _receive(api, mm, v1, r["id"], 10)
    gr2 = _receive(api, mm, v2, r["id"], 10)
    lot1, lot2 = gr1["lines"][0]["lotNo"], gr2["lines"][0]["lotNo"]
    assert (lot1, lot2) == (f"{yymmdd}-001", f"{yymmdd}-002")

    # 4. Assemble 3 T: 6 R taken FIFO from D-001, the Set Lot is T's D-001 (SD-BR-514)
    assembly = expect(
        api.post(
            ASSEMBLIES,
            json={"setItemId": t["id"], "qty": SET_QTY, "assemblyDt": mm.today.isoformat(), "warehouseId": main},
        ),
        201,
    )
    assert assembly["setLotNo"] == f"{yymmdd}-001"
    lines = expect(api.get(f"{ASSEMBLIES}/{assembly['id']}"), 200)["lines"]
    assert [(x["itemId"], x["lotNo"], dec(x["qty"])) for x in lines] == [(r["id"], lot1, SET_QTY * COMPONENT_QTY)]

    # 5. Ship and bill C1 R 2 on the FIFO-suggested Lot, C2 T 1 on the Set Lot
    suggestion = expect(
        api.get(
            STOCK_SUGGESTIONS,
            params={"itemId": r["id"], "warehouseId": main, "qty": num(2), "date": mm.today.isoformat()},
        ),
        200,
    )
    assert dec(suggestion["shortQty"]) == 0
    assert [x["lotNo"] for x in suggestion["lines"]] == [lot1]
    ship1 = _ship(api, mm, c1, r["id"], 2, suggestion["lines"][0]["lotNo"])
    ship2 = _ship(api, mm, c2, t["id"], 1, assembly["setLotNo"])
    invoice = expect(api.get(f"{SALES_INVOICES}/{ship2['salesInvoiceId']}"), 200)
    t_lines = [x["id"] for x in invoice["lines"] if x["itemId"] == t["id"]]
    assert len(t_lines) == 1

    return LotFlow(
        v1, v2, c1, c2, r, t, gr1, lot1, lot2, assembly["assemblyNo"], assembly["setLotNo"], ship1, ship2, t_lines[0]
    )


def _forward(api: ApiClient, item_id: int, lot_no: str) -> list[dict[str, Any]]:
    return expect(api.get(f"{LOT_TRACE}/forward", params={"itemId": item_id, "lotNo": lot_no}), 200)


def _backward(api: ApiClient, **query: Any) -> list[dict[str, Any]]:
    return expect(api.get(f"{LOT_TRACE}/backward", params=query), 200)


def _shape(row: dict[str, Any]) -> tuple[Any, ...]:
    """Where a row sits and what it says: (parent key, level, doc type, doc no, mov type, party, item, Lot, qty)."""
    qty = None if row["qty"] is None else dec(row["qty"])
    return (
        row["parentKey"],
        row["level"],
        row["docType"],
        row["docNo"],
        row["movType"],
        row["partyName"],
        row["itemCd"],
        row["lotNo"],
        qty,
    )


def _excel_rows(content: bytes) -> list[list[Any]]:
    """The line rows of the one sheet: below the column titles, the first row with a value in column C."""
    sheet = load_workbook(io.BytesIO(content), read_only=True).worksheets[0]
    rows = [list(r) for r in sheet.iter_rows(values_only=True)]
    title = next(i for i, r in enumerate(rows) if len(r) > 2 and r[2] is not None)
    assert len(rows[title]) >= 10
    return [r for r in rows[title + 1 :] if any(v is not None for v in r)]


def _excel_doc_no(row: dict[str, Any]) -> str | None:
    """The document number with its line, as the report writes it (MM-BR-369)."""
    if row["docNo"] is None:
        return None
    return f"{row['docNo']}-{row['docSeq']}" if row["docSeq"] is not None else row["docNo"]


def _cell_date(value: Any) -> dt.date | None:
    if value is None:
        return None
    return value.date() if isinstance(value, dt.datetime) else value


def _lot_links(db: psycopg.Connection, set_item_id: int, component_item_id: int) -> list[tuple[str, str, Decimal]]:
    with db.cursor() as cur:
        cur.execute(
            "SELECT sl.lot_no, cl.lot_no, k.qty FROM mm_lot_link k"
            " JOIN mm_lot sl ON sl.id = k.set_lot_id JOIN mm_lot cl ON cl.id = k.component_lot_id"
            " WHERE sl.item_id = %s AND cl.item_id = %s ORDER BY k.id",
            (set_item_id, component_item_id),
        )
        return list(cur.fetchall())


# MM-TS-025 ----------------------------------------------------------------------------------------------------


@pytest.mark.scenario
@pytest.mark.ts("MM-TS-025")
@pytest.mark.br("MM-BR-366")
@pytest.mark.br("MM-BR-367")
@pytest.mark.br("MM-BR-368")
@pytest.mark.br("MM-BR-369")
@pytest.mark.br("SD-BR-514")
def test_lot_trace_follows_lot_through_set_assembly_both_ways_and_excel_matches_screen(api, db, mm, flow):
    f = flow
    r_cd, t_cd = f.r["itemCd"], f.t["itemCd"]
    v1, v2 = f.v1["vName"], f.v2["vName"]
    c1, c2 = f.c1["cName"], f.c2["cName"]
    gr1_no = f.gr1["grNo"]
    asm = f.assembly_no
    issued = Decimal(SET_QTY * COMPONENT_QTY)

    # 1. Forward from R D-001: receipt V1 10 -> assembly issue 6 -> Set Lot T D-001 3 -> shipment C2 1; shipment C1 2
    forward = _forward(api, f.r["id"], f.lot1)
    assert [x["key"] for x in forward] == list(range(1, len(forward) + 1))
    assert [_shape(x) for x in forward] == [
        (None, 0, "LOT", gr1_no, None, v1, r_cd, f.lot1, None),
        (1, 1, "GR", gr1_no, "GR", v1, r_cd, f.lot1, Decimal(10)),
        (1, 1, "ASM", asm, "BI", None, r_cd, f.lot1, -issued),
        (3, 2, "LOT", asm, None, None, t_cd, f.set_lot, issued),
        (4, 3, "ASM", asm, "BP", None, t_cd, f.set_lot, Decimal(SET_QTY)),
        (4, 3, "SHIP", f.ship2["shipNo"], "DN", c2, t_cd, f.set_lot, Decimal(-1)),
        (1, 1, "SHIP", f.ship1["shipNo"], "DN", c1, r_cd, f.lot1, Decimal(-2)),
    ]
    assert all(x["docDt"] == mm.today.isoformat() for x in forward)
    assert all(x["warehouseCode"] == DEFAULT_WAREHOUSE for x in forward if x["movType"] is not None)
    assert _lot_links(db, f.t["id"], f.r["id"]) == [(f.set_lot, f.lot1, issued)]

    # 2. Backward from C2's invoice T line: shipment C2 -> Set Lot T D-001 -> component R D-001 -> receipt V1
    backward = _backward(api, invoiceLineId=f.c2_invoice_line_id)
    assert [_shape(x) for x in backward] == [
        (None, 0, "SHIP", f.ship2["shipNo"], "DN", c2, t_cd, f.set_lot, Decimal(-1)),
        (1, 1, "ASM", asm, None, None, t_cd, f.set_lot, Decimal(SET_QTY)),
        (2, 2, "GR", gr1_no, None, v1, r_cd, f.lot1, issued),
    ]

    # 3. Backward from C1's shipments today: R D-001 2 -> receipt V1. V2 and D-002 do not come up
    by_customer = _backward(api, customerId=f.c1["id"], **{"from": mm.today.isoformat(), "to": mm.today.isoformat()})
    assert [_shape(x) for x in by_customer] == [
        (None, 0, "SHIP", f.ship1["shipNo"], "DN", c1, r_cd, f.lot1, Decimal(-2)),
        (1, 1, "GR", gr1_no, None, v1, r_cd, f.lot1, Decimal(10)),
    ]
    assert all(x["partyName"] != v2 and x["lotNo"] != f.lot2 for x in by_customer)

    # 4. The forward Excel has the screen rows of step 1 (MM-BR-369)
    r = api.get(f"{LOT_TRACE}/forward/export.xlsx", params={"itemId": f.r["id"], "lotNo": f.lot1})
    assert r.status_code == 200, r.status_code
    excel = _excel_rows(r.content)
    assert len(excel) == len(forward)
    for cells, row in zip(excel, forward, strict=True):
        level, doc_type, doc_no, doc_dt, warehouse, party, item_cd, item_name, lot_no, qty = cells[:10]
        assert level == row["level"]
        if row["movType"] is not None:
            assert doc_type.endswith(f"({row['movType']})")  # the kind is in the asked language
        assert doc_no == _excel_doc_no(row)
        assert _cell_date(doc_dt) == dt.date.fromisoformat(row["docDt"])
        assert (warehouse, party, item_cd, item_name, lot_no) == (
            row["warehouseCode"],
            row["partyName"],
            row["itemCd"],
            row["itemName"],
            row["lotNo"],
        )
        assert (None if qty is None else Decimal(str(qty))) == (None if row["qty"] is None else dec(row["qty"]))

    # 5. Lot '*' is not traced
    assert _forward(api, f.r["id"], "*") == []
