"""SD sales reports agree: the open sales order report counts orders without a shipment and leaves out shipments
without an order, a closing shows the qty it gave up as lost sales, and the sales by rep, by customer and by item class
of one day add up to the same amount, Set items and the invoice's own sales rep included.

Scenario SD-TS-011 (tester/docs/scenarios/SD/). Serial: the sales order closing closes every order of the company in
its period, and the rep and item class reports are read as differences to values saved before the data is made.
No country marker: tax code NONE and whole amounts give the same results on a US and a KR test DB. The closing is
cancelled in `finally` when the test stops before step 10.
"""

from __future__ import annotations

import datetime as dt
from decimal import Decimal
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    CUSTOMERS,
    create_direct_shipment,
    create_order_shipment,
    create_sales_order,
    dec,
    expect,
    num,
    save_set_components,
)

OPEN_SALES_ORDER = "/api/sd/reports/open-sales-order"
OPEN_SALES_ORDER_DETAIL = "/api/sd/reports/open-sales-order-detail"
LOST_SALES_ORDER = "/api/sd/reports/lost-sales-order"
LOST_SALES_ORDER_DETAIL = "/api/sd/reports/lost-sales-order-detail"
PERIOD_SALES_BY_REP = "/api/sd/reports/period-sales-by-rep"
PERIOD_SALES_BY_CLASS = "/api/sd/reports/period-sales-by-class"
SALES_BY_CUSTOMER = "/api/sd/reports/sales-by-customer"
SALES_BY_CLASS = "/api/sd/reports/sales-by-class"
SALES_ORDER_CLOSING = "/api/sd/sales-order-closing"
ASSEMBLIES = "/api/sd/assemblies"

# Expected amounts of the scenario document ("기대 결과")
OPEN_SO_AMT, OPEN_SHIPPED_AMT, OPEN_REMAIN_AMT = 220, 70, 150
CLOSED_SO_AMT, CLOSED_SHIPPED_AMT, CLOSED_REMAIN_AMT = 170, 40, 130
LOST_QTY, LOST_AMT = 2, 20
SALES_AMT = 140

# The fields of a customer PUT body (UpdateCustomerRequest), sent back as read
CUSTOMER_FIELDS = (
    "shipName",
    "contact",
    "contact2",
    "phone1",
    "phone2",
    "phone3",
    "faxNo",
    "email",
    "rep",
    "priceLevel",
    "freightCharge",
    "remarks",
    "memo2",
    "memo3",
    "terms",
    "validFlag",
    "addr1",
    "addr2",
    "city",
    "state",
    "country",
    "zipCode",
    "shipAddr1",
    "shipAddr2",
    "shipCity",
    "shipState",
    "shipCountry",
    "shipZipCode",
    "shipPhone",
    "shipFax",
    "creditLimit",
    "dcStatus",
    "startDt",
    "billingFlow",
    "currencyCode",
    "taxCodeId",
    "taxPartyType",
    "businessRegNo",
    "ceoName",
    "businessType",
    "businessItem",
    "taxIncluded",
    "updatedAt",
)


def _rows(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _so_status(db: psycopg.Connection, so_id: int) -> str:
    rows = _rows(db, "SELECT status FROM sd_sales_order WHERE id = %s", so_id)
    assert len(rows) == 1
    return rows[0]["status"]


def _report(api: ApiClient, path: str, **params: Any) -> Any:
    return expect(api.get(path, params={k: v for k, v in params.items() if v is not None}), 200)


def _period(d_from: dt.date, d_to: dt.date) -> dict[str, str]:
    return {"fromDt": d_from.isoformat(), "toDt": d_to.isoformat()}


def _class_lost(rows: list[dict[str, Any]], item_class: str) -> tuple[Decimal, Decimal]:
    """Lost qty and amount of the item class row of the lost sales order summary (0 when there is no row)."""
    found = [row for row in rows if row["itemClass"] == item_class]
    assert len(found) <= 1
    return (dec(found[0]["lostQty"]), dec(found[0]["lostAmt"])) if found else (Decimal(0), Decimal(0))


def _rep_net(rows: list[dict[str, Any]], rep: str) -> Decimal:
    """Net sales of the sales rep row of the period sales report (0 when there is no row)."""
    return sum((dec(row["netAmt"]) for row in rows if row["rep"] == rep), Decimal(0))


def _period_total(rows: list[dict[str, Any]]) -> Decimal:
    """The total of the period sales report: the net sales of every row."""
    return sum((dec(row["netAmt"]) for row in rows), Decimal(0))


def _class_total(rows: list[dict[str, Any]]) -> Decimal:
    """The total of the sales by item class report: the actual (sales − credit) of every row."""
    return sum((dec(row["totalActual"]) for row in rows), Decimal(0))


def _put_customer_rep(api: ApiClient, customer_id: int, rep: str) -> dict[str, Any]:
    read = expect(api.get(f"{CUSTOMERS}/{customer_id}"), 200)
    request = {name: read.get(name) for name in CUSTOMER_FIELDS}
    if request["creditLimit"] is not None:
        request["creditLimit"] = num(request["creditLimit"])
    request["rep"] = rep
    return expect(api.put(f"{CUSTOMERS}/{customer_id}", json=request), 200)


def _close_from(api: ApiClient, close_dt: dt.date) -> dt.date:
    """The start of a closing up to close_dt: the day after the last closing (SD-BR-013), else close_dt itself."""
    closings = expect(api.get(SALES_ORDER_CLOSING), 200)
    if not closings:
        return close_dt
    last = max(dt.date.fromisoformat(row["closeDt"]) for row in closings)
    if last >= close_dt:
        pytest.fail(f"Sales orders are already closed up to {last}: an earlier test did not cancel its closing")
    return last + dt.timedelta(days=1)


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("SD-TS-011")
@pytest.mark.br("SD-BR-013")
@pytest.mark.br("SD-BR-014")
@pytest.mark.br("SD-BR-951")
@pytest.mark.br("SD-BR-952")
@pytest.mark.br("SD-BR-954")
@pytest.mark.br("SD-BR-956")
@pytest.mark.br("SD-BR-960")
@pytest.mark.br("SD-BR-961")
@pytest.mark.br("SD-BR-962")
@pytest.mark.br("SD-BR-970")
def test_open_and_lost_orders_and_sales_reports_agree(api, db, sd, run_id, base_codes, new_item, receive):
    d0 = sd.today
    d1 = d0 - dt.timedelta(days=1)
    main = sd.main_warehouse_id
    r1, r2 = base_codes["SALES_REP"][:2]
    item_class = base_codes["ITEM_CLASS"][0]
    prefix = f"SRP{run_id}"

    # 0. Values before the data: lost sales of D1 ~ D0, sales of D0's year by rep, by item class (two reports)
    lost_before = _class_lost(_report(api, LOST_SALES_ORDER, **_period(d1, d0)), item_class)
    lost_lines_before = {
        row["salesOrderLineId"]
        for row in _report(api, LOST_SALES_ORDER_DETAIL, itemClass=item_class, **_period(d1, d0))
    }
    rep_before = _report(api, PERIOD_SALES_BY_REP, yyyy=d0.year)
    class_before = _class_total(_report(api, SALES_BY_CLASS, year=d0.year))
    period_class_before = _period_total(_report(api, PERIOD_SALES_BY_CLASS, yyyy=d0.year))

    # Data: customer K of rep R1; items I (20 in at 5), SV and Set S = I x 2 (one assembled), three orders
    k = expect(api.post(CUSTOMERS, json={"cName": f"{prefix} K", "taxCodeId": sd.no_tax_id, "rep": r1}), 201)
    item = new_item("I", "INVENTORY")
    service = new_item("SV", "SERVICE")
    set_item = new_item("S", "SET")
    save_set_components(api, set_item["itemCd"], [(item["itemCd"], 2)])
    receive((item["id"], 20, 5))
    assembly = {"setItemId": set_item["id"], "qty": 1, "assemblyDt": d0.isoformat(), "warehouseId": main}
    expect(api.post(ASSEMBLIES, json=assembly), 201)
    i, sv = item["id"], service["id"]
    so1 = expect(create_sales_order(api, k["id"], d0, [(i, 10, 10), (sv, 1, 50)], sd.no_tax_id), 201)
    so2 = expect(create_sales_order(api, k["id"], d0, [(i, 2, 10)], sd.no_tax_id), 201)
    so3 = expect(create_sales_order(api, k["id"], d1, [(i, 5, 10)], sd.no_tax_id), 201)
    assert [dec(so["totSoAmt"]) for so in (so1, so2, so3)] == [150, 20, 50]
    h1 = expect(create_order_shipment(api, k["id"], d0, main, [(so1["lines"][0], 4)]), 201)
    h3 = expect(create_order_shipment(api, k["id"], d0, main, [(so3["lines"][0], 3)]), 201)
    h2 = expect(create_direct_shipment(api, k["id"], d0, main, set_item["id"], 1, 70, sd.no_tax_id), 201)
    invoice_ids = [h["salesInvoiceId"] for h in (h1, h2, h3)]
    assert all(invoice_ids), "SHIP_AND_BILL makes the invoice with the shipment"

    closing_id = None
    try:
        # 1. Open orders of K: SO2 without a shipment counts, the shipment H2 without an order does not
        rows = [
            r for r in _report(api, OPEN_SALES_ORDER, cName=prefix, **_period(d1, d0)) if r["customerId"] == k["id"]
        ]
        assert len(rows) == 1
        assert dec(rows[0]["soAmt"]) == OPEN_SO_AMT
        assert dec(rows[0]["shippedAmt"]) == OPEN_SHIPPED_AMT
        assert dec(rows[0]["remainAmt"]) == OPEN_REMAIN_AMT

        # 2. The open order lines of K
        rows = _report(api, OPEN_SALES_ORDER_DETAIL, customerId=k["id"], **_period(d1, d0))
        got = sorted((r["soNo"], r["itemCd"], dec(r["remainQty"]), dec(r["remainAmt"])) for r in rows)
        expected = sorted(
            [
                (so1["soNo"], item["itemCd"], 6, 60),
                (so1["soNo"], service["itemCd"], 1, 50),
                (so2["soNo"], item["itemCd"], 2, 20),
                (so3["soNo"], item["itemCd"], 2, 20),
            ]
        )
        assert got == expected

        # 3. Close the orders of D1: SO3 is closed, SO1 and SO2 are not
        period = {"fromDt": _close_from(api, d1).isoformat(), "closeDt": d1.isoformat()}
        closed = expect(api.post(f"{SALES_ORDER_CLOSING}/close", json=period), 200)
        closing_id = closed["closingId"]
        assert _so_status(db, so3["id"]) == "CL"
        assert _so_status(db, so1["id"]) == "RE"
        assert _so_status(db, so2["id"]) == "SO"

        # 4. The open orders of K without SO3
        rows = [
            r for r in _report(api, OPEN_SALES_ORDER, cName=prefix, **_period(d1, d0)) if r["customerId"] == k["id"]
        ]
        assert len(rows) == 1
        assert dec(rows[0]["soAmt"]) == CLOSED_SO_AMT
        assert dec(rows[0]["shippedAmt"]) == CLOSED_SHIPPED_AMT
        assert dec(rows[0]["remainAmt"]) == CLOSED_REMAIN_AMT

        # 5. Lost sales of I's item class: SO3's 2 left unshipped. Other orders this closing closed in the period are
        #    counted from the detail, so the summary difference is ours plus theirs
        detail = _report(api, LOST_SALES_ORDER_DETAIL, itemClass=item_class, **_period(d1, d0))
        ours = [r for r in detail if r["cName"] == k["cName"]]
        assert [(r["soNo"], r["itemCd"], dec(r["lostQty"]), dec(r["lostAmt"])) for r in ours] == [
            (so3["soNo"], item["itemCd"], LOST_QTY, LOST_AMT)
        ]
        others = [r for r in detail if r["cName"] != k["cName"] and r["salesOrderLineId"] not in lost_lines_before]
        other_qty = sum((dec(r["lostQty"]) for r in others), Decimal(0))
        other_amt = sum((dec(r["lostAmt"]) for r in others), Decimal(0))
        lost_after = _class_lost(_report(api, LOST_SALES_ORDER, **_period(d1, d0)), item_class)
        assert lost_after[0] - lost_before[0] == LOST_QTY + other_qty
        assert lost_after[1] - lost_before[1] == LOST_AMT + other_amt

        # 6. K moves to rep R2
        assert _put_customer_rep(api, k["id"], r2)["rep"] == r2

        # 7. Sales by rep follow the invoice's rep R1, not the customer's rep now
        rep_after = _report(api, PERIOD_SALES_BY_REP, yyyy=d0.year)
        assert _rep_net(rep_after, r1) - _rep_net(rep_before, r1) == SALES_AMT
        assert _rep_net(rep_after, r2) - _rep_net(rep_before, r2) == 0
        reps = _rows(db, "SELECT rep FROM sd_sales_invoice WHERE id = ANY(%s)", invoice_ids)
        assert [row["rep"] for row in reps] == [r1] * 3

        # 8. Sales of K on D0
        rows = [
            r for r in _report(api, SALES_BY_CUSTOMER, cName=prefix, **_period(d0, d0)) if r["customerId"] == k["id"]
        ]
        assert [(r["type"], dec(r["amount"])) for r in rows] == [("IV", SALES_AMT)]

        # 9. Both item class reports grow by the same 140, the Set item S's 70 included
        assert _class_total(_report(api, SALES_BY_CLASS, year=d0.year)) - class_before == SALES_AMT
        assert _period_total(_report(api, PERIOD_SALES_BY_CLASS, yyyy=d0.year)) - period_class_before == SALES_AMT

        # 10. Cancel the closing: SO3 shipped 3, so it reopens as RE, and the closing record is gone
        expect(api.post(f"{SALES_ORDER_CLOSING}/cancel", json={"closingId": closing_id}), 200)
        cancelled, closing_id = closing_id, None
        assert _so_status(db, so3["id"]) == "RE"
        assert _rows(db, "SELECT id FROM sd_sales_order_closing WHERE id = %s", cancelled) == []
    finally:
        if closing_id is not None:
            api.post(f"{SALES_ORDER_CLOSING}/cancel", json={"closingId": closing_id})
