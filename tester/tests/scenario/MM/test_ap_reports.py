"""MM accounts payable reports: AP status, AP aging by due date and vendor balance in a period (supplier invoices).

Scenario MM-TS-012 (tester/docs/scenarios/MM/MM-TS-012.md). D0 is today in the company time zone, Dn n days before and
D+n n days after. The expected ages and amounts are the scenario's values, not calculated again. The reports show every
vendor, so the test reads only the rows of its own vendor V; it does not change company-wide state and runs in parallel.
"""

from __future__ import annotations

import datetime as dt
from decimal import Decimal
from typing import Any

import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    code_in_use,
    create_ap_payment,
    create_goods_receipt,
    create_supplier_invoice,
    create_vendor,
    dec,
    expect,
    receipt_line,
)

AP_STATUS = "/api/mm/reports/ap-status"
AP_AGING = "/api/mm/reports/ap-aging"
VENDOR_BALANCE = "/api/mm/reports/vendor-balance"
VENDOR_BALANCE_DETAIL = "/api/mm/reports/vendor-balance-detail"

AGING_DAYS = 30
BALANCE_PERIOD_DAYS = 120

# AP status buckets (MM-BR-972) for 30-day terms
CURRENT = 0  # Current
TERM_1_30 = 1  # 1~30
TERM_31_60 = 2  # 31~60
OVER_90 = 4  # >90

# Prerequisite data of the scenario: (receipt and invoice day offset, due day offset, qty); price 10 everywhere
PRC = 10
S1 = (-40, -35, 10)
S2 = (-10, 20, 20)
S3 = (-200, -170, 5)
PAY_S2 = 50
NO_INVOICE_RECEIPT = (-5, 3)

# Expected results (scenario table "기대 결과")
S1_TOT = Decimal(100)
S2_BAL = Decimal(150)
S3_TOT = Decimal(50)
D0_STATUS = {"S3": (170, OVER_90, S3_TOT), "S1": (35, TERM_31_60, S1_TOT), "S2": (-20, CURRENT, S2_BAL)}
D30_STATUS = {"S3": (140, OVER_90, S3_TOT), "S1": (5, TERM_1_30, S1_TOT)}
AGING_AMOUNTS = {
    "apAmt": Decimal(350),
    "closedAmt": Decimal(50),
    "balAmt": Decimal(300),
    "curAmt": Decimal(150),
    "oneAmt": Decimal(0),
    "twoAmt": Decimal(100),
    "threeAmt": Decimal(0),
    "fourAmt": Decimal(50),
}
VENDOR_BALANCE_AMT = Decimal(250)


def _invoiced_receipt(
    api: ApiClient,
    vendor_id: int,
    item_id: int,
    warehouse: int,
    d0: dt.date,
    offsets: tuple[int, int, int],
    ref_no: str,
) -> dict[str, Any]:
    """A receipt of the item and a supplier invoice of all of it on the same day, at the receipt price (no PV).

    ref_no is the vendor's invoice number, required and unique per vendor (MM-BR-764).
    """
    day, due, qty = offsets
    doc_dt = d0 + dt.timedelta(days=day)
    gr = expect(
        create_goods_receipt(api, vendor_id, doc_dt, warehouse, [receipt_line(item_id, qty, PRC, warehouse)]), 201
    )
    lines = [(gr["lines"][0]["id"], qty, PRC)]
    due_dt = d0 + dt.timedelta(days=due)
    return expect(create_supplier_invoice(api, vendor_id, doc_dt, lines, ref_no=ref_no, due_dt=due_dt), 201)


def _status_of_vendor(api: ApiClient, as_of: dt.date, vendor_id: int) -> list[dict[str, Any]]:
    report = expect(api.get(AP_STATUS, params={"curDt": as_of.isoformat(), "days": AGING_DAYS}), 200)
    return [row for row in report["rows"] if row["vendorId"] == vendor_id]


def _by_invoice(rows: list[dict[str, Any]], invoices: dict[str, dict[str, Any]]) -> dict[str, tuple[int, int, Decimal]]:
    """The rows as name -> (age, bucket, balance), the name being S1, S2 or S3 of the scenario."""
    names = {invoice["id"]: name for name, invoice in invoices.items()}
    return {names[row["supplierInvoiceId"]]: (row["aging"], row["bucket"], dec(row["balAmt"])) for row in rows}


@pytest.mark.scenario
@pytest.mark.ts("MM-TS-012")
@pytest.mark.br("MM-BR-971")
@pytest.mark.br("MM-BR-972")
@pytest.mark.br("MM-BR-973")
@pytest.mark.br("MM-BR-974")
@pytest.mark.br("MM-BR-975")
@pytest.mark.br("MM-BR-978")
@pytest.mark.br("MM-BR-751")
def test_ap_reports_age_by_due_date_and_keep_the_balance_inside_the_period(
    api: ApiClient, mm, data_key: str, stock_item: dict[str, Any]
) -> None:
    d0 = mm.today
    main = mm.main_warehouse_id
    vendor_name = f"APR{data_key}"
    vendor = create_vendor(api, vendor_name, mm.no_tax_id)
    v = vendor["id"]
    item = stock_item["id"]

    # 1~3. Receipts with supplier invoices S1, S2, S3
    invoices = {
        "S1": _invoiced_receipt(api, v, item, main, d0, S1, f"{data_key}S1"),
        "S2": _invoiced_receipt(api, v, item, main, d0, S2, f"{data_key}S2"),
        "S3": _invoiced_receipt(api, v, item, main, d0, S3, f"{data_key}S3"),
    }
    # 4. Payment on D0 clears 50 of S2
    pay_method = code_in_use(api, "AP_PAYMENT_METHOD")
    expect(create_ap_payment(api, v, d0, pay_method, PAY_S2, [(invoices["S2"]["id"], PAY_S2)]), 201)
    # 5. A receipt without an invoice is no payable
    day, qty = NO_INVOICE_RECEIPT
    expect(
        create_goods_receipt(api, v, d0 + dt.timedelta(days=day), main, [receipt_line(item, qty, PRC, main)]),
        201,
    )

    # Step 1: AP status on D0 — age from the due date
    assert _by_invoice(_status_of_vendor(api, d0, v), invoices) == D0_STATUS

    # Step 2: AP aging on D0 — S2 is Current by its due date (by its invoice date it would be 1~30)
    report = expect(api.get(AP_AGING, params={"curDt": d0.isoformat(), "days": AGING_DAYS}), 200)
    rows = [row for row in report["rows"] if row["vendorId"] == v]
    assert len(rows) == 1
    assert {name: dec(value) for name, value in rows[0]["amounts"].items()} == AGING_AMOUNTS

    # Step 3: AP status on D30 — S2 is dated after it, so it is not there
    assert _by_invoice(_status_of_vendor(api, d0 - dt.timedelta(days=30), v), invoices) == D30_STATUS

    # Step 4: vendor balance of D120 ~ D0 — S3 is before the period
    period = {"fromDt": (d0 - dt.timedelta(days=BALANCE_PERIOD_DAYS)).isoformat(), "toDt": d0.isoformat()}
    balance = expect(api.get(VENDOR_BALANCE, params={**period, "vName": vendor_name}), 200)
    balance_rows = [row for row in balance["rows"] if row["vendorId"] == v]
    assert [dec(row["balAmt"]) for row in balance_rows] == [VENDOR_BALANCE_AMT]

    # Step 5: the detail of V in the same period — S1 and S2, the same total as step 4
    detail = expect(api.get(VENDOR_BALANCE_DETAIL, params={**period, "vendorIds": [v]}), 200)
    detail_rows = [row for row in detail["rows"] if row["vendorId"] == v]
    names = {invoice["id"]: name for name, invoice in invoices.items()}
    assert {names.get(row["supplierInvoiceId"]): dec(row["amounts"]["balAmt"]) for row in detail_rows} == {
        "S1": S1_TOT,
        "S2": S2_BAL,
    }
    assert len(detail_rows) == 2
    assert dec(detail["baseTotal"]["balAmt"]) == VENDOR_BALANCE_AMT
