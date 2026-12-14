"""MM-TS-013: item master integrity — type change, stock values ignored, set components, alternate items, barcodes and
image.

Not serial: it changes no company-wide setting. No country marker: whole prices and amounts only.
Errors are checked in ko and en (error_lang) by code; every run makes its own data. DB checks are SELECT only.
The three image files in tests/data/ were drawn for this test (no third-party content): JPEG A about 20 KB, JPEG B about
2 KB, and a PNG saved under the name p.jpg.
"""

from __future__ import annotations

import random
from pathlib import Path
from typing import Any

import psycopg
import pytest
from psycopg.rows import dict_row

from quro_tester.api import ApiClient
from quro_tester.data import (
    ITEMS,
    SET_ITEMS,
    code_in_use,
    company_today,
    create_item,
    create_stock_item,
    create_unplanned_receipt,
    dec,
    expect,
    expect_problem,
    get_item,
    num,
    unique_key,
    warehouse_id,
)

ALTERNATE_GROUPS = "/api/bc/alternate-item-groups"
ALTERNATE_ITEMS = "/api/bc/alternate-items"
BARCODE_PREVIEW = "/api/bc/item-barcodes/preview"
DATA = Path(__file__).resolve().parents[2] / "data"

# Values the item API sends back that a PUT takes (UpdateItemRequest); numbers go back through num()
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
    "updatedAt",
)

# MM-BR-816: a barcode is 20 digits at most, so a start number of 20 nines makes the first barcode 21 digits long
TOO_LONG_START_NO = "9" * 20


def _one(db: psycopg.Connection, sql: str, *params: Any) -> dict[str, Any] | None:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchone()


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _item_update(item: dict[str, Any], **changes: Any) -> dict[str, Any]:
    """The PUT body of a read item, every value as read, then the changes."""
    request = {name: item[name] for name in ITEM_FIELDS}
    for name in ("usdPrc", "soUsdPrc", "reorderPoint"):
        request[name] = num(request[name])
    request.update(changes)
    return request


def _put_item(client: ApiClient, api: ApiClient, item_id: int, **changes: Any) -> Any:
    """PUT the item as read now (fresh updatedAt) with the changes."""
    return client.put(f"{ITEMS}/{item_id}", json=_item_update(get_item(api, item_id), **changes))


def _save_set(client: ApiClient, set_cd: str, components: list[tuple[str, int]]) -> Any:
    added = [{"id": None, "itemCd": code, "qty": num(qty), "updatedAt": None} for code, qty in components]
    return client.post(
        f"{SET_ITEMS}/batch", params={"itemCd": set_cd}, json={"added": added, "updated": [], "deleted": []}
    )


def _group_row(api: ApiClient, item_class: str, group_id: int) -> dict[str, Any]:
    rows = expect(api.get(ALTERNATE_GROUPS, params={"itemClass": item_class}), 200)
    found = [row for row in rows if row["id"] == group_id]
    assert found, f"Alternate item group {group_id} is not in item class {item_class}"
    return found[0]


def _save_groups(client: ApiClient, item_class: str, **rows: list[dict[str, Any]]) -> Any:
    request = {"itemClass": item_class, "added": [], "updated": [], "deleted": []}
    request.update(rows)
    return client.post(f"{ALTERNATE_GROUPS}/batch", json=request)


def _alternate_group(api: ApiClient, group_cd: str) -> dict[str, Any]:
    return expect(api.get(ALTERNATE_ITEMS, params={"groupCode": group_cd}), 200)


def _save_alternates(client: ApiClient, group: dict[str, Any], item_cds: list[str]) -> Any:
    request = {
        "groupId": group["id"],
        "added": item_cds,
        "updated": [],
        "deleted": [],
        "moveConfirmed": False,
        "updatedAt": group["updatedAt"],
    }
    return client.post(f"{ALTERNATE_ITEMS}/batch", json=request)


def _put_image(client: ApiClient, item_cd: str, name: str, content: bytes) -> Any:
    return client.put(f"{ITEMS}/{item_cd}/image", files={"file": (name, content, "image/jpeg")})


@pytest.fixture
def data(api: ApiClient, run_id: str, base_codes: dict[str, list[str]]) -> dict[str, Any]:
    """MM-TS-013 "사전 데이터": items I1, I2, service SV, set S; an unplanned receipt of 5 I1 for 50; the images."""
    prefix = f"IM{unique_key(run_id)}"
    item_class = base_codes["ITEM_CLASS"][0]
    today = company_today(api)
    main = warehouse_id(api)

    i1 = create_stock_item(api, f"{prefix}1", item_class)
    i2 = create_stock_item(api, f"{prefix}2", item_class)
    sv = create_item(api, f"{prefix}S", item_class, "SERVICE")
    s = create_stock_item(api, f"{prefix}T", item_class, "SET")
    dept = code_in_use(api, "DEPARTMENT")
    expect(create_unplanned_receipt(api, today, dept, main, i1["id"], 5, 50), 201)
    assert dec(get_item(api, i1["id"])["onhandQty"]) == 5

    return {
        "prefix": prefix,
        "item_class": item_class,
        "i1": i1,
        "i2": i2,
        "sv": sv,
        "s": s,
        "jpeg_a": (DATA / "item_image_a.jpg").read_bytes(),
        "jpeg_b": (DATA / "item_image_b.jpg").read_bytes(),
        "png_as_jpg": (DATA / "p.jpg").read_bytes(),
    }


@pytest.mark.api
@pytest.mark.ts("MM-TS-013")
@pytest.mark.br("MM-BR-804")
@pytest.mark.br("MM-BR-806")
@pytest.mark.br("MM-BR-811")
@pytest.mark.br("MM-BR-812")
@pytest.mark.br("MM-BR-813")
@pytest.mark.br("MM-BR-814")
@pytest.mark.br("MM-BR-816")
@pytest.mark.br("MM-BR-817")
@pytest.mark.br("MM-BR-821")
@pytest.mark.br("MM-BR-822")
@pytest.mark.br("SD-BR-501")
@pytest.mark.br("SD-BR-502")
@pytest.mark.br("SD-BR-503")
@pytest.mark.br("SD-BR-504")
def test_item_master_integrity(api, db, error_lang, data):
    prefix, item_class = data["prefix"], data["item_class"]
    i1, i2, sv, s = data["i1"], data["i2"], data["sv"], data["s"]
    jpeg_a, jpeg_b = data["jpeg_a"], data["jpeg_b"]
    assert len(jpeg_a) > len(jpeg_b)

    # 1. An item with stock cannot change its type
    expect_problem(_put_item(error_lang, api, i1["id"], itemType="SERVICE"), 422, "MM-E-806")
    assert _one(db, "SELECT type FROM bc_item WHERE id = %s", i1["id"])["type"] == "INVENTORY"

    # 2-3. Stock values in a new item request are ignored: no stock, the purchase price is the moving average cost
    request = {
        "itemCd": f"{prefix}K",
        "itemName": f"{prefix}K ITEM",
        "itemType": "INVENTORY",
        "itemClass": item_class,
        "taxable": True,
        "usdPrc": 10,
        "onhandQty": 100,
        "mvgCost": 999,
        "stkVal": 5000,
    }
    k = expect(api.post(ITEMS, json=request), 201)
    k = get_item(api, k["id"])
    assert dec(k["onhandQty"]) == 0
    assert dec(k["stkVal"]) == 0
    assert dec(k["mvgCost"]) == 10
    assert _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s", k["id"]) == 0

    def set_rows() -> int:
        return _count(db, "SELECT count(*) FROM sd_bom WHERE parent_item_id = %s", s["id"])

    # 4. The same component twice
    expect_problem(_save_set(error_lang, s["itemCd"], [(i1["itemCd"], 1), (i1["itemCd"], 2)]), 422, "SD-E-504")
    assert set_rows() == 0

    # 5. A service item as a component: the good I2 row is not saved either
    expect_problem(_save_set(error_lang, s["itemCd"], [(i2["itemCd"], 1), (sv["itemCd"], 1)]), 422, "SD-E-502")
    assert set_rows() == 0

    # 6. Component qty 0
    expect_problem(_save_set(error_lang, s["itemCd"], [(i2["itemCd"], 0)]), 422, "SD-E-503")
    assert set_rows() == 0

    # 7. An inventory item cannot have components
    expect_problem(_save_set(error_lang, i1["itemCd"], [(i2["itemCd"], 1)]), 422, "SD-E-501")

    # 8. S has no component
    assert expect(api.get(SET_ITEMS, params={"itemCd": s["itemCd"]}), 200)["components"] == []

    # 9. Alternate item group G in I1's item class
    group_cd = f"AG{prefix[2:]}"
    rows = expect(
        _save_groups(api, item_class, added=[{"altItemGroupCd": group_cd, "altItemGroupName": f"{group_cd} GROUP"}]),
        200,
    )
    g = next(row for row in rows if row["altItemGroupCd"] == group_cd)

    def group_of(item: dict[str, Any]) -> int | None:
        row = _one(db, "SELECT alternate_item_group_id FROM bc_item WHERE id = %s", item["id"])
        return row["alternate_item_group_id"]

    # 10. A service item in the rows: nothing is saved, the error row is SV
    problem = expect_problem(
        _save_alternates(error_lang, _alternate_group(api, group_cd), [i2["itemCd"], sv["itemCd"]]), 422, "MM-E-812"
    )
    assert problem["args"][0] == sv["itemCd"]
    assert group_of(i2) is None

    # 11. I2 alone joins G
    expect(_save_alternates(api, _alternate_group(api, group_cd), [i2["itemCd"]]), 200)
    assert group_of(i2) == g["id"]

    # 12. A group with items cannot be deleted: a conflict, 409 (AlternateItemGroupService throws ConflictException)
    stored = _group_row(api, item_class, g["id"])
    r = _save_groups(error_lang, item_class, deleted=[{"id": g["id"], "updatedAt": stored["updatedAt"]}])
    expect_problem(r, 409, "MM-E-814")
    assert _count(db, "SELECT count(*) FROM bc_alternate_item_group WHERE id = %s", g["id"]) == 1

    # 13. The group code changes to AH...
    new_cd = f"AH{prefix[2:]}"
    stored = _group_row(api, item_class, g["id"])
    updated = {"id": g["id"], "altItemGroupCd": new_cd, "altItemGroupName": stored["altItemGroupName"]}
    updated["updatedAt"] = stored["updatedAt"]
    expect(_save_groups(api, item_class, updated=[updated]), 200)

    # 14. I2 stays in the group: items point to the group by id
    expect(api.get(f"{ITEMS}/{i2['id']}"), 200)
    renamed = _alternate_group(api, new_cd)
    assert renamed["id"] == g["id"]
    assert [item["itemCd"] for item in renamed["items"]] == [i2["itemCd"]]
    assert group_of(i2) == g["id"]

    def barcode(item: dict[str, Any]) -> str | None:
        return _one(db, "SELECT upc_code FROM bc_item WHERE id = %s", item["id"])["upc_code"]

    # 15. A barcode another item has (a 7-digit number of this run)
    b = str(random.randint(1_000_000, 9_999_999))
    expect(_put_item(api, api, i1["id"], upcCode=b), 200)
    problem = expect_problem(_put_item(error_lang, api, i2["id"], upcCode=b), 422, "MM-E-817")
    assert i1["itemCd"] in str(problem["args"][0])
    assert not barcode(i2)

    # 16. A start number whose barcodes would be longer than 20 digits
    params = {"itemClass": item_class, "validFlag": "Y", "startNo": TOO_LONG_START_NO}
    expect_problem(error_lang.get(BARCODE_PREVIEW, params=params), 422, "MM-E-816")
    assert barcode(i1) == b
    assert not barcode(i2)

    # 17-18. JPEG A, then the smaller JPEG B (the API answers with no body)
    r = _put_image(api, i1["itemCd"], "a.jpg", jpeg_a)
    assert r.is_success, r.status_code
    r = _put_image(api, i1["itemCd"], "b.jpg", jpeg_b)
    assert r.is_success, r.status_code

    # 19. The whole image is B: no tail of A is left
    r = api.get(f"{ITEMS}/{i1['itemCd']}/image")
    assert r.status_code == 200
    assert len(r.content) == len(jpeg_b)
    assert r.content == jpeg_b

    # 20. A PNG named .jpg is refused by its content; the image stays B
    expect_problem(_put_image(error_lang, i1["itemCd"], "p.jpg", data["png_as_jpg"]), 400, "MM-E-821")
    assert bytes(_one(db, "SELECT img FROM bc_item WHERE id = %s", i1["id"])["img"]) == jpeg_b
