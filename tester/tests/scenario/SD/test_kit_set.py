"""SD Kit and Set: a Kit shipment expands to FIFO components; a Set is assembled at component cost and taken apart.

Scenario SD-TS-022 (tester/docs/scenarios/SD/SD-TS-022.md). The negative stock mode is ALLOW_IN_MONTH, so the assembly
check of short components is seen to hold in that mode too (SD-BR-514). Stock movements and mm_lot_link are only read
with SELECT. The whole flow runs once per error language (ko, en); the error steps 4, 5 and 7 are judged by their code.
"""

from __future__ import annotations

from collections.abc import Callable
from decimal import Decimal
from typing import Any

import psycopg
import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    create_direct_shipment,
    create_goods_receipt,
    create_item,
    dec,
    expect,
    expect_problem,
    get_sales_invoice,
    receipt_line,
    save_set_components,
)

ASSEMBLIES = "/api/sd/assemblies"

KIT_QTY = 2
KIT_PRICE = 100
SET_QTY = 4
SHORT_SET_QTY = 10
DISASSEMBLE_QTY = 1
A_COST = Decimal(15)  # moving average of A: (5 × 10 + 5 × 20) ÷ 10, per item (MM-BR-005)
B_COST = Decimal(5)
NO_LOT = "*"

Movement = tuple[str, Decimal, str, int | None, Decimal, Decimal]


def _movements(db: psycopg.Connection, item_id: int, ref_key: str | None = None) -> list[Movement]:
    """(mov type, qty, Lot, set item ID, price, amount) of the item's movements in id order; one document if given."""
    sql = (
        "SELECT m.mov_type, m.qty, l.lot_no, m.set_item_id, m.prc, m.amount FROM mm_goods_movement m"
        " JOIN mm_lot l ON l.id = m.lot_id WHERE m.item_id = %s"
    )
    params: list[Any] = [item_id]
    if ref_key is not None:
        sql += " AND m.ref_key = %s"
        params.append(ref_key)
    with db.cursor() as cur:
        cur.execute(sql + " ORDER BY m.id", params)
        return [(t, dec(q), lot, s, dec(p), dec(a)) for t, q, lot, s, p, a in cur.fetchall()]


def _lot_links(db: psycopg.Connection, assembly_id: int) -> list[tuple[str, int, str, Decimal]]:
    """(Set Lot, component item ID, component Lot, qty) of the assembly's Lot links in id order (MM-BR-368)."""
    with db.cursor() as cur:
        cur.execute(
            "SELECT sl.lot_no, cl.item_id, cl.lot_no, k.qty FROM mm_lot_link k"
            " JOIN mm_lot sl ON sl.id = k.set_lot_id JOIN mm_lot cl ON cl.id = k.component_lot_id"
            " WHERE k.assembly_id = %s ORDER BY k.id",
            (assembly_id,),
        )
        return [(s, i, c, dec(q)) for s, i, c, q in cur.fetchall()]


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _assemble(client: ApiClient, sd: Any, set_item_id: int, qty: int) -> Any:
    """POST an assembly into MAIN today; no locationId, so the Set goes to Location '*'."""
    request = {
        "setItemId": set_item_id,
        "qty": qty,
        "assemblyDt": sd.today.isoformat(),
        "warehouseId": sd.main_warehouse_id,
    }
    return client.post(ASSEMBLIES, json=request)


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("SD-TS-022")
@pytest.mark.br("SD-BR-511")
@pytest.mark.br("SD-BR-512")
@pytest.mark.br("SD-BR-513")
@pytest.mark.br("SD-BR-514")
@pytest.mark.br("SD-BR-515")
@pytest.mark.br("SD-BR-516")
@pytest.mark.br("SD-BR-517")
@pytest.mark.br("SD-BR-518")
@pytest.mark.br("MM-BR-007")
@pytest.mark.parametrize("negative_stock_mode", ["ALLOW_IN_MONTH"], indirect=True)
def test_kit_shipment_expands_fifo_and_set_assembly_costs_components_and_disassembles(
    api: ApiClient,
    db: psycopg.Connection,
    error_lang: ApiClient,
    negative_stock_mode: str,
    sd: Any,
    data_key: str,
    base_codes: dict[str, list[str]],
    vendor: dict[str, Any],
    customer: dict[str, Any],
    receive: Callable[..., dict[str, Any]],
) -> None:
    main = sd.main_warehouse_id
    yymmdd = sd.today.strftime("%y%m%d")
    lot1, lot2 = f"{yymmdd}-001", f"{yymmdd}-002"
    item_class = base_codes["ITEM_CLASS"][0]

    # Prerequisite 3-4: A lot-managed, B not; Kit K = A 1 + B 2 showing components; lot-managed Set S = A 1 + B 1
    a = create_item(api, f"{data_key}A", item_class, "INVENTORY", lot_managed=True)
    b = create_item(api, f"{data_key}B", item_class, "INVENTORY", lot_managed=False)
    k = create_item(api, f"{data_key}K", item_class, "KIT", showComponents=True)
    s = create_item(api, f"{data_key}S", item_class, "SET", lot_managed=True)
    save_set_components(api, k["itemCd"], [(a["itemCd"], 1), (b["itemCd"], 2)])
    save_set_components(api, s["itemCd"], [(a["itemCd"], 1), (b["itemCd"], 1)])

    # Prerequisite 5: A 5 at 10 (Lot D-001), A 5 at 20 (Lot D-002), B 10 at 5 (Lot '*')
    gr1 = receive((a["id"], 5, 10))
    gr2 = receive((a["id"], 5, 20), (b["id"], 10, 5))
    assert gr1["lines"][0]["lotNo"] == lot1
    assert [line["lotNo"] for line in gr2["lines"]] == [lot2, NO_LOT]

    # 1. Ship K 2 at 100, no Location or Lot: K does not move, A −2 from D-001 (FIFO), B −4 (SD-BR-512, SD-BR-518)
    shipment = expect(
        create_direct_shipment(api, customer["id"], sd.today, main, k["id"], KIT_QTY, KIT_PRICE, sd.no_tax_id), 201
    )
    assert shipment["salesInvoiceId"] is not None  # SHIP_AND_BILL: the shipment made its invoice (SD-BR-167)
    ship_no = shipment["shipNo"]
    assert _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s", k["id"]) == 0
    assert _movements(db, a["id"], ship_no) == [("DN", Decimal(-2), lot1, k["id"], A_COST, Decimal(-30))]
    assert _movements(db, b["id"], ship_no) == [("DN", Decimal(-4), NO_LOT, k["id"], B_COST, Decimal(-20))]
    # The Kit line shows the Lots the save assigned to its components (SD-BR-518)
    assert [(c["itemId"], dec(c["qty"]), c["lotNo"]) for c in shipment["lines"][0]["components"]] == [
        (a["id"], Decimal(2), lot1),
        (b["id"], Decimal(4), NO_LOT),
    ]

    # 2. The invoice: K line amount 200, under it A 2 and B 4 without amounts (SD-BR-511, SD-BR-517)
    invoice = get_sales_invoice(api, shipment["salesInvoiceId"])
    assert [line["itemId"] for line in invoice["lines"]] == [k["id"]]
    line = invoice["lines"][0]
    assert dec(line["dnAmt"]) == KIT_QTY * KIT_PRICE
    assert line["showComponents"] is True
    assert [(c["itemId"], dec(c["qty"])) for c in line["components"]] == [(a["id"], Decimal(2)), (b["id"], Decimal(4))]
    assert all(not any("amt" in key.lower() or "prc" in key.lower() for key in c) for c in line["components"])

    # 3. Assemble S 4: A −4 FIFO (D-001 3, D-002 1), B −4, S +4 at 20 = (4 × 15 + 4 × 5) ÷ 4 on new Set Lot D-001
    created = expect(_assemble(api, sd, s["id"], SET_QTY), 201)
    assembly_id, assembly_no = created["id"], created["assemblyNo"]
    assert created["setLotNo"] == lot1
    assert _movements(db, a["id"], assembly_no) == [
        ("BI", Decimal(-3), lot1, None, A_COST, Decimal(-45)),
        ("BI", Decimal(-1), lot2, None, A_COST, Decimal(-15)),
    ]
    assert _movements(db, b["id"], assembly_no) == [("BI", Decimal(-4), NO_LOT, None, B_COST, Decimal(-20))]
    assert _movements(db, s["id"]) == [("BP", Decimal(SET_QTY), lot1, None, Decimal(20), Decimal(80))]
    assert _lot_links(db, assembly_id) == [(lot1, a["id"], lot1, Decimal(3)), (lot1, a["id"], lot2, Decimal(1))]
    assembly = expect(api.get(f"{ASSEMBLIES}/{assembly_id}"), 200)
    assert dec(assembly["header"]["amt"]) == 80

    # 4. Assemble S 10: A has 4 left, refused even in ALLOW_IN_MONTH (SD-BR-514); no assembly is saved
    assemblies_of_s = "SELECT count(*) FROM mm_assembly WHERE set_item_id = %s"
    expect_problem(_assemble(error_lang, sd, s["id"], SHORT_SET_QTY), 422, "SD-E-514")
    assert _count(db, assemblies_of_s, s["id"]) == 1
    assert len(_movements(db, s["id"])) == 1

    # 5. A goods receipt of S: a Set is not bought (SD-BR-513); nothing is received
    refused = create_goods_receipt(error_lang, vendor["id"], sd.today, main, [receipt_line(s["id"], 1, 20, main)])
    expect_problem(refused, 422, "SD-E-513")
    assert _count(db, "SELECT count(*) FROM mm_goods_receipt_line WHERE item_id = %s", s["id"]) == 0

    # 6. Disassemble 1: S −1 from Set Lot D-001 (DA); A +1 to D-002, the last Lot used, at 15; B +1 '*' at 5 (SD-BR-516)
    taken_apart = expect(api.post(f"{ASSEMBLIES}/{assembly_id}/disassemble", json={"qty": DISASSEMBLE_QTY}), 201)
    da_no = taken_apart["assemblyNo"]
    assert _movements(db, s["id"], da_no) == [("DA", Decimal(-1), lot1, None, Decimal(20), Decimal(-20))]
    assert _movements(db, a["id"], da_no) == [("DR", Decimal(1), lot2, None, A_COST, A_COST)]
    assert _movements(db, b["id"], da_no) == [("DR", Decimal(1), NO_LOT, None, B_COST, B_COST)]

    # 7. Void the assembly with the updatedAt read after step 6: it has a disassembly (SD-BR-516); nothing changes
    moves_before = {item["id"]: _movements(db, item["id"]) for item in (a, b, s)}
    header = expect(api.get(f"{ASSEMBLIES}/{assembly_id}"), 200)["header"]
    void = error_lang.post(f"{ASSEMBLIES}/{assembly_id}/void", json={"updatedAt": header["updatedAt"]})
    expect_problem(void, 409, "SD-E-516")
    assert expect(api.get(f"{ASSEMBLIES}/{assembly_id}"), 200)["header"]["status"] == "OP"
    assert {item["id"]: _movements(db, item["id"]) for item in (a, b, s)} == moves_before
