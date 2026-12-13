"""SD-TS-010: customer name change (rename keeps the documents on the customer id), customer merge (documents and
balance move to the target, the source goes out of use), and no delete of a customer with documents.

Steps 1-6 are the normal flow and run once. Steps 7 and 9-13 expect errors and run in ko and en (error_lang) on their
own customers. Step 8 needs user U whose role has neither the customer master nor the name change menu: it changes the
shared role R of BC-TS-003 (fixture `role_r`), so it is a serial test of its own. Customer names carry the test's key,
which starts with run_id. Tax code NONE and whole amounts: no country marker. DB checks are SELECT only.
"""

from __future__ import annotations

from typing import Any

import pytest

from quro_tester.api import ApiClient, describe
from quro_tester.data import (
    CUSTOMERS,
    SALES_INVOICES,
    create_ar_receipt,
    create_customer,
    create_direct_invoice,
    create_sales_order,
    dec,
    expect,
    expect_problem,
)
from quro_tester.users import ITEM_SCREEN, create_user, menu_ids, new_password, ok, set_role_menus

CHANGE = "/api/bc/change-customer-name"
PREVIEW = f"{CHANGE}/preview"

CUSTOMER_SQL = "SELECT c_name, price_level, valid_flag FROM bc_customer WHERE id = %s"
DOCUMENT_CUSTOMER_SQL = {
    "sd_sales_order": "SELECT customer_id FROM sd_sales_order WHERE id = %s",
    "sd_sales_invoice": "SELECT customer_id FROM sd_sales_invoice WHERE id = %s",
    "sd_ar_receipt": "SELECT customer_id FROM sd_ar_receipt WHERE id = %s",
}
CUSTOMER_EXISTS_SQL = "SELECT count(*) FROM bc_customer WHERE id = %s"


def _one(db, sql: str, *args: Any) -> tuple:
    with db.cursor() as cur:
        cur.execute(sql, args)
        return cur.fetchone()


def _change(client: ApiClient, customer_id: int, new_name: str, mode: str, target_id: int | None) -> Any:
    request = {
        "customerId": customer_id,
        "newName": new_name,
        "expectedMode": mode,
        "expectedTargetCustomerId": target_id,
    }
    return client.post(CHANGE, json=request)


def _counts(counts: dict[str, Any]) -> tuple[int, int, int, int]:
    """(sales orders, invoices and Credit Memos, receipts, opening balances): the counts the scenario gives."""
    return counts["salesOrders"], counts["invoices"], counts["receipts"], counts["openingBalances"]


def _named_customer(api: ApiClient, name: str, tax_id: int) -> dict[str, Any]:
    return create_customer(api, name, tax_id, cName=name)


@pytest.mark.scenario
@pytest.mark.ts("SD-TS-010")
@pytest.mark.br("SD-BR-302")
@pytest.mark.br("SD-BR-308")
@pytest.mark.br("SD-BR-310")
@pytest.mark.br("SD-BR-311")
@pytest.mark.br("SD-BR-312")
@pytest.mark.br("SD-BR-313")
def test_change_customer_name_renames_then_merges_documents_and_balance(api, db, sd, data_key, service_item):
    sv = service_item["id"]
    a = _named_customer(api, f"ALPHA {data_key}", sd.no_tax_id)
    b = _named_customer(api, f"BETA {data_key}", sd.no_tax_id)
    order = expect(create_sales_order(api, a["id"], sd.today, [(sv, 1, 100)], sd.no_tax_id), 201)
    invoice_a = expect(create_direct_invoice(api, a["id"], sd.today, [(sv, 1, 300)], sd.no_tax_id), 201)
    receipt = expect(create_ar_receipt(api, a["id"], sd.today, 100, [(invoice_a["id"], 100, 0)]), 201)
    expect(create_direct_invoice(api, b["id"], sd.today, [(sv, 1, 50)], sd.no_tax_id), 201)
    before = _one(db, CUSTOMER_SQL, a["id"])

    # 1: the preview of a rename normalizes the name and counts the documents that follow the customer id
    preview = expect(api.get(PREVIEW, params={"customerId": a["id"], "newName": f"  gamma {data_key} "}), 200)
    assert (preview["mode"], preview["newName"], preview["targetCustomerId"]) == ("RENAME", f"GAMMA {data_key}", None)
    assert _counts(preview["counts"]) == (1, 1, 1, 0)
    assert _one(db, CUSTOMER_SQL, a["id"]) == before

    # 2: the rename changes the customer name only; the price level stays (SD-BR-311)
    done = expect(_change(api, a["id"], f"  gamma {data_key} ", "RENAME", None), 200)
    assert done["mode"] == "RENAME"
    assert _one(db, CUSTOMER_SQL, a["id"]) == (f"GAMMA {data_key}", f"ALPHA {data_key}", before[2])

    # 3: the invoice follows the customer id and shows the new name
    assert expect(api.get(f"{CUSTOMERS}/{a['id']}"), 200)["cName"] == f"GAMMA {data_key}"
    read = expect(api.get(f"{SALES_INVOICES}/{invoice_a['id']}"), 200)
    assert (read["customerId"], read["customerName"]) == (a["id"], f"GAMMA {data_key}")

    # 4: a name another customer has is a merge into that customer
    preview = expect(api.get(PREVIEW, params={"customerId": a["id"], "newName": f"BETA {data_key}"}), 200)
    assert (preview["mode"], preview["targetCustomerId"]) == ("MERGE", b["id"])
    assert _counts(preview["counts"]) == (1, 1, 1, 0)

    # 5: the merge moves the documents to B and takes A out of use (SD-BR-312)
    done = expect(_change(api, a["id"], f"BETA {data_key}", "MERGE", b["id"]), 200)
    assert done["mode"] == "MERGE"
    assert _counts(done["counts"]) == (1, 1, 1, 0)
    moved = {"sd_sales_order": order, "sd_sales_invoice": invoice_a, "sd_ar_receipt": receipt}
    for table, document in moved.items():
        assert _one(db, DOCUMENT_CUSTOMER_SQL[table], document["id"]) == (b["id"],), table
    assert _one(db, CUSTOMER_SQL, a["id"])[2] == "N"

    # 6: the AR balance moved with the invoice (SD-BR-308): A 0, B 200 + 50
    read_a = expect(api.get(f"{CUSTOMERS}/{a['id']}"), 200)
    read_b = expect(api.get(f"{CUSTOMERS}/{b['id']}"), 200)
    assert (read_a["validFlag"], dec(read_a["balAmt"])) == ("N", 0)
    assert dec(read_b["balAmt"]) == 250


@pytest.mark.scenario
@pytest.mark.ts("SD-TS-010")
@pytest.mark.br("SD-BR-307")
@pytest.mark.br("SD-BR-310")
@pytest.mark.br("SD-BR-313")
def test_change_customer_name_same_name_or_changed_preview_refused_customer_with_documents_kept(
    api, error_lang, db, sd, data_key, service_item
):
    lang = error_lang.lang.upper()
    a = _named_customer(api, f"ALPHA {data_key}{lang}", sd.no_tax_id)
    b = _named_customer(api, f"BETA {data_key}{lang}", sd.no_tax_id)
    n = _named_customer(api, f"NODOC {data_key}{lang}", sd.no_tax_id)
    expect(create_direct_invoice(api, b["id"], sd.today, [(service_item["id"], 1, 50)], sd.no_tax_id), 201)
    beta, other = f"BETA {data_key}{lang}", f"OTHER {data_key}{lang}"
    n_before = _one(db, CUSTOMER_SQL, n["id"])

    # 7: the new name is the customer's own name (SD-BR-310)
    expect_problem(_change(error_lang, b["id"], beta, "MERGE", b["id"]), 422, "SD-E-310")

    # 9-11: the confirmed mode or target no longer holds: nothing changes (SD-BR-313)
    expect_problem(_change(error_lang, n["id"], beta, "RENAME", None), 409, "Common-E-004")
    expect_problem(_change(error_lang, n["id"], beta, "MERGE", a["id"]), 409, "Common-E-004")
    expect_problem(_change(error_lang, n["id"], other, "MERGE", b["id"]), 409, "Common-E-004")
    assert _one(db, CUSTOMER_SQL, n["id"]) == n_before

    # 12: a customer with documents is not deleted; the message tells to take it out of use (SD-BR-307)
    read_b = expect(api.get(f"{CUSTOMERS}/{b['id']}"), 200)
    r = error_lang.delete(f"{CUSTOMERS}/{b['id']}", params={"updatedAt": read_b["updatedAt"]})
    expect_problem(r, 422, "SD-E-307")
    assert _one(db, CUSTOMER_EXISTS_SQL, b["id"]) == (1,)

    # 13: a customer without documents is deleted
    read_n = expect(api.get(f"{CUSTOMERS}/{n['id']}"), 200)
    r = error_lang.delete(f"{CUSTOMERS}/{n['id']}", params={"updatedAt": read_n["updatedAt"]})
    assert r.status_code == 204, describe(r)
    assert _one(db, CUSTOMER_EXISTS_SQL, n["id"]) == (0,)


@pytest.mark.scenario
@pytest.mark.serial
@pytest.mark.ts("SD-TS-010")
@pytest.mark.br("SD-BR-313")
def test_change_customer_name_without_menu_refused(api, error_lang, user_client, role_r, db, sd, data_key, run_id):
    lang = error_lang.lang
    role_id, _ = role_r
    n = _named_customer(api, f"NODOC {data_key}{lang.upper()}", sd.no_tax_id)
    n_before = _one(db, CUSTOMER_SQL, n["id"])

    # Prior data 7: R keeps only the item master (read only): no customer master, no customer name change menu
    item_menu = menu_ids(api, ITEM_SCREEN)[ITEM_SCREEN]
    ok(set_role_menus(api, role_id, {item_menu: False}))
    user_id = f"t{run_id}-u10-{lang}".lower()
    p0, p1 = new_password(), new_password()
    create_user(api, user_id, p0, role_id)
    client = user_client(lang)
    r = client.login(user_id, p0)
    assert r.status_code == 200, describe(r)
    r = client.change_password(p0, p1)
    assert r.status_code == 200, describe(r)
    r = client.login(user_id, p1)
    assert r.status_code == 200, describe(r)

    # 8: the run needs Full Access to the customer name change menu (SD-BR-313, BC-BR-214)
    r = _change(client, n["id"], f"OTHER {data_key}{lang.upper()}", "RENAME", None)
    expect_problem(r, 403, "Common-E-007")
    assert _one(db, CUSTOMER_SQL, n["id"]) == n_before
