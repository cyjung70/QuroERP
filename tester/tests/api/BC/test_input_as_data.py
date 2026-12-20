"""BC-TS-005: input values stay data (quotes, SQL text and % are only characters), and a used item is not deleted but
taken out of use.

Steps 1-5 are the normal flow and run once; steps 6-8 expect errors and run in ko and en (tester/AGENTS.md §5.4).
The bc_item and bc_customer counts are read with SELECT only. Tests of the same run add their own rows in parallel, so
the rows this run did not make are counted apart: they must stay as they were (nothing deleted), and this test's
rows (their names carry its key, which starts with run_id) must be exactly the ones it made.
"""

from __future__ import annotations

from typing import Any

import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    CUSTOMERS,
    ITEMS,
    code_in_use,
    company_today,
    create_customer,
    create_item,
    create_sales_order,
    create_unplanned_receipt,
    expect,
    expect_problem,
    tax_code_id,
    unique_key,
    warehouse_id,
)

# The fields of an item update request (UpdateItemRequest): the update replaces them all, so they are sent as read
ITEM_FIELDS = (
    "itemName",
    "itemName2",
    "itemDesc",
    "itemType",
    "unit",
    "itemClass",
    "validFlag",
    "usdPrc",
    "soUsdPrc",
    "upcCode",
    "location",
    "reorderPoint",
    "memo1",
    "memo2",
    "memo3",
    "memo4",
    "memo5",
    "itemGrade",
    "taxable",
    "vatKind",
    "lotManaged",
    "locationManaged",
    "showComponents",
)

CUSTOMER_COUNT_SQL = """
SELECT count(*) FILTER (WHERE strpos(coalesce(t.c_name, ''), %(run_id)s) = 0),
       count(*) FILTER (WHERE strpos(coalesce(t.c_name, ''), %(key)s) > 0)
FROM bc_customer t JOIN bc_company c ON c.id = t.company_id
WHERE c.company_code = %(company)s
"""
ITEM_COUNT_SQL = """
SELECT count(*) FILTER (WHERE strpos(t.item_cd, %(run_id)s) = 0 AND strpos(coalesce(t.item_name, ''), %(run_id)s) = 0),
       count(*) FILTER (WHERE strpos(t.item_cd, %(key)s) > 0 OR strpos(coalesce(t.item_name, ''), %(key)s) > 0)
FROM bc_item t JOIN bc_company c ON c.id = t.company_id
WHERE c.company_code = %(company)s
"""
ITEM_EXISTS_SQL = "SELECT count(*) FROM bc_item WHERE id = %s"
MOVEMENT_SQL = "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s"
ORDER_SQL = "SELECT count(*) FROM sd_sales_order WHERE customer_id = %s"


def _one(db, sql: str, args: Any) -> tuple:
    with db.cursor() as cur:
        cur.execute(sql, args)
        return cur.fetchone()


def _counts(db, sql: str, settings, run_id: str, key: str) -> tuple[int, int]:
    """(rows this run did not make, rows of this test) of the company."""
    return _one(db, sql, {"run_id": run_id, "key": key, "company": settings.company_code})


def _customer_and_stock_item(api: ApiClient, key: str, base_codes: dict[str, list[str]]) -> tuple[dict, dict]:
    """Prior data 1-2: customer C (tax code NONE) and inventory item I with an unplanned receipt of 1 for 10."""
    customer = create_customer(api, f"{key}C", tax_code_id(api))
    item = create_item(api, f"{key}I", base_codes["ITEM_CLASS"][0], "INVENTORY")
    receipt = create_unplanned_receipt(
        api, company_today(api), code_in_use(api, "DEPARTMENT"), warehouse_id(api), item["id"], 1, 10
    )
    expect(receipt, 201)
    return customer, item


@pytest.mark.api
@pytest.mark.ts("BC-TS-005")
@pytest.mark.br("SD-BR-302")
def test_input_values_saved_and_searched_as_data_nothing_deleted(api, db, settings, run_id, base_codes):
    key = unique_key(run_id)
    customers_before = _counts(db, CUSTOMER_COUNT_SQL, settings, run_id, key)[0]
    items_before = _counts(db, ITEM_COUNT_SQL, settings, run_id, key)[0]
    _customer_and_stock_item(api, key, base_codes)

    # 1: a quote in the name is a character; the name is stored trimmed in upper case (SD-BR-302)
    saved = create_customer(api, key, tax_code_id(api), cName=f"o'brien {key}")
    assert saved["cName"] == f"O'BRIEN {key}"
    assert _counts(db, CUSTOMER_COUNT_SQL, settings, run_id, key) == (customers_before, 2)

    # 2: the quote is searched as a character
    found = expect(api.get(CUSTOMERS, params={"cName": f"O'BRIEN {key}"}), 200)
    assert [c["id"] for c in found["items"]] == [saved["id"]]

    # 3: SQL text in the condition finds nothing
    found = expect(api.get(CUSTOMERS, params={"cName": "' OR '1'='1"}), 200)
    assert found["items"] == []
    assert found["total"] == 0

    # 4: SQL text in an item name is saved as it is and runs nothing
    name = f"X'); DELETE FROM bc_item; -- {key}"
    request = {
        "itemCd": f"{key}X",
        "itemName": name,
        "itemType": "INVENTORY",
        "itemClass": base_codes["ITEM_CLASS"][0],
        "taxable": True,
    }
    item = expect(api.post(ITEMS, json=request), 201)
    assert item["itemName"] == name
    assert _counts(db, ITEM_COUNT_SQL, settings, run_id, key) == (items_before, 2)

    # 5: % and quotes are characters, not a wildcard or SQL
    found = expect(api.get(ITEMS, params={"itemName": "%' OR 1=1 --"}), 200)
    assert found["items"] == []
    assert found["total"] == 0

    # End: no row of the company was deleted by any of the inputs
    assert _counts(db, CUSTOMER_COUNT_SQL, settings, run_id, key) == (customers_before, 2)
    assert _counts(db, ITEM_COUNT_SQL, settings, run_id, key) == (items_before, 2)


@pytest.mark.api
@pytest.mark.ts("BC-TS-005")
@pytest.mark.br("MM-BR-807")
@pytest.mark.br("MM-BR-809")
def test_used_item_delete_refused_not_in_use_item_refused_on_order(api, error_lang, db, run_id, base_codes):
    key = unique_key(run_id)
    customer, item = _customer_and_stock_item(api, key, base_codes)

    # 6: an item with a stock movement is not deleted; the message tells to take it out of use (MM-BR-807).
    # The receipt changed the item's stock and cost, so the delete sends the updatedAt read now, not the one of creation
    read = expect(api.get(f"{ITEMS}/{item['id']}"), 200)
    r = error_lang.delete(f"{ITEMS}/{item['id']}", params={"updatedAt": read["updatedAt"]})
    expect_problem(r, 422, "MM-E-807")
    assert _one(db, ITEM_EXISTS_SQL, (item["id"],))[0] == 1
    assert _one(db, MOVEMENT_SQL, (item["id"],))[0] >= 1

    # 7: it is taken out of use instead
    current = api.get(f"{ITEMS}/{item['id']}")
    assert current.status_code == 200
    read = current.json()
    update = {field: read.get(field) for field in ITEM_FIELDS}
    update["validFlag"] = "N"
    update["updatedAt"] = read["updatedAt"]
    changed = expect(api.put(f"{ITEMS}/{item['id']}", json=update), 200)
    assert changed["validFlag"] == "N"

    # 8: the server refuses an item not in use on a new sales order (MM-BR-809)
    r = create_sales_order(error_lang, customer["id"], company_today(api), [(item["id"], 1, 10)], tax_code_id(api))
    expect_problem(r, 422, "MM-E-809")
    assert _one(db, ORDER_SQL, (customer["id"],))[0] == 0
