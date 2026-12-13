"""MM inventory reports: item list All, item transactions, inventory aging and inventory statement.

Scenario MM-TS-011 (tester/docs/scenarios/MM/MM-TS-011.md). D0 is today in the company time zone and P day 15 of last
month. The expected quantities and amounts are the scenario's values, not calculated again.

Inventory aging and the inventory statement sum every item of an item class, so the test keeps the total of all their
rows before it makes any data and compares the increase. That is only exact when nothing else runs at the same time:
the test is serial.
"""

from __future__ import annotations

import datetime as dt
from collections import Counter
from decimal import Decimal
from typing import Any

import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    code_in_use,
    create_customer,
    create_direct_shipment,
    create_goods_receipt,
    create_item,
    create_order_shipment,
    create_sales_order,
    create_unplanned_receipt,
    create_vendor,
    dec,
    delete_goods_receipt,
    expect,
    last_month_day,
    receipt_line,
    unique_key,
)

ITEM_LIST = "/api/mm/reports/item-list"
ITEM_TRANSACTIONS = "/api/mm/reports/item-transactions"
INVENTORY_AGING = "/api/mm/reports/inventory-aging"
INVENTORY_STATEMENT = "/api/mm/reports/inventory-statement"

INVENTORY = "INVENTORY"
AGING_TERMS = 15
PAST_DAY = 15  # P = day 15 of last month

# Prerequisite data of the scenario
UR_I1_QTY = 10
UR_I1_AMT = 100
UR_I2_QTY = 100000
UR_I2_AMT = 100000
G1_QTY = 5
G2_QTY = 3
GR_PRC = 10
SHIP_QTY = 4
SHIP_PRC = 20
SV_QTY = 1
SV_PRC = 50

# Expected results (scenario table "기대 결과")
ONHAND_I1 = Decimal(11)
ONHAND_I2 = Decimal(100000)
SV_ROWS = Counter(
    {("SO", Decimal(1), Decimal(50)): 1, ("SH", Decimal(-1), Decimal(50)): 1, ("IV", Decimal(-1), Decimal(50)): 1}
)
I1_SHIP_QTY = Decimal(-4)
I1_INVOICE_QTY = Decimal(-4)
I1_G1_QTY = Decimal(5)
I1_UR_QTY = Decimal(10)
AGING_D0_TERM1 = Decimal(11)
AGING_D0_TERM6 = Decimal(100000)
AGING_P_TERM6 = Decimal(100010)
STATEMENT_CARRY_OVER = Decimal(100010)
STATEMENT_PURCHASE = Decimal(5)
STATEMENT_SALES = Decimal(4)
STATEMENT_DIFF = Decimal(0)
STATEMENT_ONHAND = Decimal(100011)
STATEMENT_SALES_AMT = Decimal(80)

AGING_COLUMNS = [f"term{n}Qty" for n in range(1, 7)]
STATEMENT_COLUMNS = ["carryOverQty", "purchaseQty", "salesQty", "diffQty", "onhandQty", "salesAmt"]


def _totals(rows: list[dict[str, Any]], columns: list[str]) -> dict[str, Decimal]:
    """The total row of a summary report: the sum of every item class row, per column."""
    return {column: sum((dec(row[column]) for row in rows), Decimal(0)) for column in columns}


def _increase(after: dict[str, Decimal], before: dict[str, Decimal]) -> dict[str, Decimal]:
    return {column: after[column] - before[column] for column in after}


def _aging(api: ApiClient, as_of: dt.date) -> dict[str, Decimal]:
    rows = expect(api.get(INVENTORY_AGING, params={"curDt": as_of.isoformat(), "terms": AGING_TERMS}), 200)
    return _totals(rows, AGING_COLUMNS)


def _statement(api: ApiClient, as_of: dt.date) -> dict[str, Decimal]:
    rows = expect(api.get(INVENTORY_STATEMENT, params={"curDt": as_of.isoformat(), "itemType": INVENTORY}), 200)
    return _totals(rows, STATEMENT_COLUMNS)


def _transactions(api: ApiClient, item_id: int, start: dt.date, end: dt.date) -> list[dict[str, Any]]:
    params = {"itemId": item_id, "from": start.isoformat(), "to": end.isoformat()}
    return expect(api.get(ITEM_TRANSACTIONS, params=params), 200)


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("MM-TS-011")
@pytest.mark.br("MM-BR-604")
@pytest.mark.br("MM-BR-651")
@pytest.mark.br("MM-BR-655")
@pytest.mark.br("MM-BR-657")
@pytest.mark.br("MM-BR-819")
def test_inventory_reports_show_every_item_and_the_balance_at_the_report_date(
    api: ApiClient, mm, run_id: str, base_codes: dict[str, list[str]]
) -> None:
    d0 = mm.today
    past = last_month_day(d0, PAST_DAY)
    main = mm.main_warehouse_id
    tax = mm.no_tax_id

    # 0. Totals before any data of this test
    aging_d0_before = _aging(api, d0)
    aging_p_before = _aging(api, past)
    statement_before = _statement(api, d0)

    # 1. Vendor V, customer C, items I1, I2 (Inventory) and SV (Service); item codes start with IR{run_id}
    key = f"IR{unique_key(run_id)[:13]}"
    item_class = base_codes["ITEM_CLASS"][0]
    vendor = create_vendor(api, f"{key}V", tax)
    customer = create_customer(api, f"{key}C", tax)
    i1 = create_item(api, f"{key}I1", item_class, INVENTORY)
    i2 = create_item(api, f"{key}I2", item_class, INVENTORY)
    sv = create_item(api, f"{key}SV", item_class, "SERVICE")

    # 2. Unplanned receipts on P
    dept = code_in_use(api, "DEPARTMENT")
    ur = expect(create_unplanned_receipt(api, past, dept, main, i1["id"], UR_I1_QTY, UR_I1_AMT), 201)
    expect(create_unplanned_receipt(api, past, dept, main, i2["id"], UR_I2_QTY, UR_I2_AMT), 201)

    # 3. Receipt G1 kept, receipt G2 deleted (its receipt and reversal net to 0 in the purchase column)
    g1 = expect(create_goods_receipt(api, vendor["id"], d0, main, [receipt_line(i1["id"], G1_QTY, GR_PRC, main)]), 201)
    g2 = expect(create_goods_receipt(api, vendor["id"], d0, main, [receipt_line(i1["id"], G2_QTY, GR_PRC, main)]), 201)
    expect(delete_goods_receipt(api, g2), 204)

    # 4. Direct shipment of I1 (the invoice comes with it, SHIP_AND_BILL)
    shipment = expect(create_direct_shipment(api, customer["id"], d0, main, i1["id"], SHIP_QTY, SHIP_PRC, tax), 201)

    # 5. Sales order of SV, shipped from its order line
    so = expect(create_sales_order(api, customer["id"], d0, [(sv["id"], SV_QTY, SV_PRC)], tax), 201)
    expect(create_order_shipment(api, customer["id"], d0, main, [(so["lines"][0], SV_QTY)]), 201)

    # Step 1: item list All keeps the item with on hand 100,000 or more
    page = expect(
        api.get(ITEM_LIST, params={"itemType": INVENTORY, "itemCd": key, "stockOption": "All"}),
        200,
    )
    onhand = {row["itemCd"]: dec(row["onhandQty"]) for row in page["rows"]}
    assert onhand == {i1["itemCd"]: ONHAND_I1, i2["itemCd"]: ONHAND_I2}

    # Step 2: a service item shows its order, shipment and invoice
    sv_rows = _transactions(api, sv["id"], d0 - dt.timedelta(days=120), d0)
    assert Counter((row["docType"], dec(row["qty"]), dec(row["amount"])) for row in sv_rows) == SV_ROWS

    # Step 3: I1 newest day first; the deleted G2 is not there
    i1_rows = _transactions(api, i1["id"], past - dt.timedelta(days=1), d0)
    dates = [dt.date.fromisoformat(row["docDt"]) for row in i1_rows]
    assert dates == sorted(dates, reverse=True)
    assert Counter((row["docType"], row["docDt"], dec(row["qty"])) for row in i1_rows) == Counter(
        {
            ("SH", d0.isoformat(), I1_SHIP_QTY): 1,
            ("IV", d0.isoformat(), I1_INVOICE_QTY): 1,
            ("GR", d0.isoformat(), I1_G1_QTY): 1,
            ("UR", past.isoformat(), I1_UR_QTY): 1,
        }
    )
    docs = {(row["docType"], row["docId"]) for row in i1_rows}
    assert ("GR", g1["id"]) in docs
    assert ("GR", g2["id"]) not in docs
    assert ("SH", shipment["id"]) in docs
    assert ("UR", ur["id"]) in docs

    # Step 4: aging at D0 — I1 in term 1 (delivered today), I2 in term 6 (never delivered)
    aging_d0 = _increase(_aging(api, d0), aging_d0_before)
    assert aging_d0 == {
        "term1Qty": AGING_D0_TERM1,
        "term2Qty": Decimal(0),
        "term3Qty": Decimal(0),
        "term4Qty": Decimal(0),
        "term5Qty": Decimal(0),
        "term6Qty": AGING_D0_TERM6,
    }

    # Step 5: aging at P — the balance at P (I1 10, I2 100000), not today's qty
    aging_p = _increase(_aging(api, past), aging_p_before)
    assert aging_p == {
        "term1Qty": Decimal(0),
        "term2Qty": Decimal(0),
        "term3Qty": Decimal(0),
        "term4Qty": Decimal(0),
        "term5Qty": Decimal(0),
        "term6Qty": AGING_P_TERM6,
    }

    # Step 6: statement — opening without a carry-over row, the deleted receipt nets out in purchases, not in sales
    statement = _increase(_statement(api, d0), statement_before)
    assert statement == {
        "carryOverQty": STATEMENT_CARRY_OVER,
        "purchaseQty": STATEMENT_PURCHASE,
        "salesQty": STATEMENT_SALES,
        "diffQty": STATEMENT_DIFF,
        "onhandQty": STATEMENT_ONHAND,
        "salesAmt": STATEMENT_SALES_AMT,
    }
