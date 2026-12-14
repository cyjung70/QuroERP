"""SD AR balance on an as-of date: Credit Memo application lines keep their own dates, so a past balance does not move
when the application is saved again; the balance detail filters by the as-of balance, not the balance now; and the
statement list cuts by customers, not by document rows.

Scenario SD-TS-012 (tester/docs/scenarios/SD/). Not serial: the reports are read with the customer name prefix
ARB{run_id} and only rows of that prefix are looked at. No country marker: tax code NONE, service items only and whole
amounts give the same results on a US and a KR test DB.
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
    create_ar_receipt,
    create_credit_memo,
    create_direct_invoice,
    credit_application,
    dec,
    expect,
    num,
    put_credit_application,
)

CUSTOMER_BALANCE = "/api/sd/reports/customer-balance"
CUSTOMER_BALANCE_DETAIL = "/api/sd/reports/customer-balance-detail"
CUSTOMER_STATEMENT = "/api/sd/reports/customer-statement"

# Credit Memo reasons cm_reason01..08 in order (SD-BR-208): only the second, Price Adjustment (no restock)
PRICE_ADJUSTMENT = [False, True, False, False, False, False, False, False]

# Amounts of the scenario document ("사전 데이터", "기대 결과")
INVOICE_A, MEMO_M1, MEMO_M2 = 300, 100, 50
APPLY_M1, APPLY_M2 = 60, 40
INVOICE_B1, INVOICE_B2, INVOICE_C = 100, 200, 500
K1_BALANCE, K2_BALANCE, K3_BALANCE = 150, 300, 500


def _rows(db: psycopg.Connection, sql: str, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


def _report(api: ApiClient, path: str, **params: Any) -> Any:
    return expect(api.get(path, params={k: v for k, v in params.items() if v is not None}), 200)


def _ours(rows: list[dict[str, Any]], prefix: str) -> list[dict[str, Any]]:
    return [row for row in rows if row["cName"].startswith(prefix)]


def _balances(api: ApiClient, as_of: dt.date, prefix: str) -> dict[int, Decimal]:
    """Customer balance summary on the as-of date: customer ID -> balance, rows of the prefix only."""
    report = _report(api, CUSTOMER_BALANCE, toDt=as_of.isoformat(), cName=prefix)
    return {row["customerId"]: dec(row["amounts"]["balAmt"]) for row in _ours(report["rows"], prefix)}


def _detail(api: ApiClient, as_of: dt.date, prefix: str, customer_id: int) -> list[dict[str, Any]]:
    """Customer balance detail of one customer on the as-of date, document rows in report order."""
    params = {"toDt": as_of.isoformat(), "cName": prefix, "customerIds": [customer_id]}
    report = expect(api.get(CUSTOMER_BALANCE_DETAIL, params=params), 200)
    return [row for row in _ours(report["rows"], prefix) if row["customerId"] == customer_id]


def _doc_balances(rows: list[dict[str, Any]]) -> dict[int, Decimal]:
    return {row["salesInvoiceId"]: dec(row["amounts"]["balAmt"]) for row in rows}


def _customer(api: ApiClient, name: str, tax_id: int) -> dict[str, Any]:
    return expect(api.post(CUSTOMERS, json={"cName": name, "taxCodeId": tax_id}), 201)


@pytest.mark.scenario
@pytest.mark.ts("SD-TS-012")
@pytest.mark.br("SD-BR-251")
@pytest.mark.br("SD-BR-253")
@pytest.mark.br("SD-BR-257")
@pytest.mark.br("SD-BR-801")
@pytest.mark.br("SD-BR-805")
@pytest.mark.br("SD-BR-807")
def test_ar_balance_as_of_date_uses_line_dates_and_cuts_by_customer(api, db, sd, run_id, service_item):
    d0 = sd.today
    d1, d2, d3 = (d0 - dt.timedelta(days=n) for n in (1, 2, 3))
    prefix = f"ARB{run_id}"
    no_tax, sv = sd.no_tax_id, service_item["id"]

    # Data: K1 with invoice A and Credit Memos M1, M2; K2 with invoices B1, B2; K3 with invoice C, received on D0
    k1 = _customer(api, f"{prefix} K1", no_tax)
    k2 = _customer(api, f"{prefix} K2", no_tax)
    k3 = _customer(api, f"{prefix} K3", no_tax)
    a = expect(create_direct_invoice(api, k1["id"], d3, [(sv, 1, INVOICE_A)], no_tax), 201)
    m1 = expect(create_credit_memo(api, k1["id"], d3, PRICE_ADJUSTMENT, [(sv, 1, MEMO_M1)], no_tax), 201)
    m2 = expect(create_credit_memo(api, k1["id"], d3, PRICE_ADJUSTMENT, [(sv, 1, MEMO_M2)], no_tax), 201)
    expect(create_direct_invoice(api, k2["id"], d3, [(sv, 1, INVOICE_B1)], no_tax), 201)
    expect(create_direct_invoice(api, k2["id"], d3, [(sv, 1, INVOICE_B2)], no_tax), 201)
    c = expect(create_direct_invoice(api, k3["id"], d3, [(sv, 1, INVOICE_C)], no_tax), 201)
    expect(create_ar_receipt(api, k3["id"], d0, INVOICE_C, [(c["id"], INVOICE_C, 0)]), 201)

    # M1 applied 60 to A on D2, then M2 applied 40 on D0 in a second save that keeps the M1 line as it is
    window = credit_application(api, a["id"])
    expect(put_credit_application(api, window, d2, [{"creditMemoId": m1["id"], "clsAmt": APPLY_M1}]), 200)
    window = credit_application(api, a["id"])
    kept = [
        {"id": line["id"], "creditMemoId": line["creditMemoId"], "clsAmt": num(line["clsAmt"])}
        for line in window["lines"]
    ]
    lines = [*kept, {"creditMemoId": m2["id"], "clsAmt": APPLY_M2}]
    expect(put_credit_application(api, window, d0, lines), 200)

    # 1. On D2 only M1's 60 is applied: A 240, M1 −40, M2 −50, K1 150. Each line keeps its date; the header has the last
    rows = _detail(api, d2, prefix, k1["id"])
    assert _doc_balances(rows) == {a["id"]: 240, m1["id"]: -40, m2["id"]: -50}
    assert dec(rows[-1]["cumAmt"]) == K1_BALANCE
    clears = _rows(
        db,
        "SELECT l.credit_memo_id, l.cls_dt, h.cls_dt AS header_dt FROM sd_cm_clear l"
        " JOIN sd_cm_apply h ON h.id = l.cm_apply_id WHERE h.sales_invoice_id = %s AND h.apply_flag = 'I'",
        a["id"],
    )
    assert {row["credit_memo_id"]: row["cls_dt"] for row in clears} == {m1["id"]: d2, m2["id"]: d0}
    assert {row["header_dt"] for row in clears} == {d0}

    # 2. On D0 both applications count: A 200, M1 −40, M2 −10, K1 150
    rows = _detail(api, d0, prefix, k1["id"])
    assert _doc_balances(rows) == {a["id"]: 200, m1["id"]: -40, m2["id"]: -10}
    assert dec(rows[-1]["cumAmt"]) == K1_BALANCE

    # 3. On D1 the three customers: K3's receipt comes after the as-of date
    assert _balances(api, d1, prefix) == {k1["id"]: K1_BALANCE, k2["id"]: K2_BALANCE, k3["id"]: K3_BALANCE}

    # 4. C has no balance now but 500 on D1, so the detail shows it
    assert _doc_balances(_detail(api, d1, prefix, k3["id"])) == {c["id"]: K3_BALANCE}

    # 5. Statement list of at most 2 customers: K1 and K2, though K1 alone has three documents
    report = _report(api, CUSTOMER_STATEMENT, toDt=d1.isoformat(), cName=prefix, rows=2)
    rows = _ours(report["rows"], prefix)
    assert [row["customerId"] for row in rows] == [k1["id"], k2["id"]]

    # 6. On D0 K3's balance is 0, so it is not in the summary
    assert _balances(api, d0, prefix) == {k1["id"]: K1_BALANCE, k2["id"]: K2_BALANCE}
