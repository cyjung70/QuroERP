"""Master uploads: real data lengths, the screen's checks, the whole file refused on one wrong row, no stock.

Scenario MM-TS-016 (tester/docs/scenarios/MM/MM-TS-016.md). The files are UTF-8 CSV made in tmp_path; their column names
are the API property names (MM-BR-826, MM-BR-860, SD-BR-315). Item rows are numbered from the first data row, customer
rows by file line (the heading is line 1), as each API documents it. The whole test runs once per error language, so its
business keys get a fresh random part each time.
"""

from __future__ import annotations

import csv
from pathlib import Path
from typing import Any

import httpx
import psycopg
import pytest

from quro_tester.api import ApiClient
from quro_tester.config import Settings
from quro_tester.data import dec, expect, expect_problem, unique_key

ITEM_UPLOADS = "/api/bc/items/uploads"
ITEMS = "/api/bc/items"
VENDOR_UPLOADS = "/api/mm/vendors/uploads"
VENDORS = "/api/mm/vendors"
CUSTOMER_UPLOADS = "/api/sd/customers/uploads"
VALIDATE = "/validate"

ITEM_COLUMNS = ["itemCd", "itemName", "itemType", "unit", "itemClass", "usdPrc"]
VENDOR_COLUMNS = ["vName", "phone1", "zipCode"]
# A customer needs a ship-to name (SD-BR-301)
CUSTOMER_COLUMNS = ["cName", "shipName", "phone1", "rep", "zipCode", "taxCode"]

# The KR company needs the tax party type of a vendor and a customer (MM-BR-872, SD-BR-332)
KR_PARTY_COLUMN = "taxPartyType"
KR_PARTY = "INDIVIDUAL"

ITEM_TYPE = "INVENTORY"
UNIT = "EA"
PRICE_A = 10
PRICE_B = 5
ZIP = "12345"
NO_TAX = "NONE"

# Expected values of the scenario ("기대 결과")
F2_ROW_COUNT = 4
TOO_LONG = "MM-E-825"
INVALID_CODE = "MM-E-801"
# Row -> (column in lower case, reason)
F2_ERRORS = {3: ("itemname", TOO_LONG), 4: ("itemcd", INVALID_CODE)}
ITEM_FILE_ERROR = "MM-E-826"
ITEM_ROW_ERRORS = "MM-E-828"
UNKNOWN_COLUMN = "onhandQty"
CREATED = 2
CUSTOMER_DUPLICATE_ROW = 3


def _text(prefix: str, length: int, fill: str = "X") -> str:
    """A text of exactly `length` characters that starts with the business key, so it is unique to this test."""
    return f"{prefix} ".ljust(length, fill)


def _csv(tmp_path: Path, name: str, columns: list[str], rows: list[list[Any]]) -> Path:
    path = tmp_path / name
    with path.open("w", encoding="utf-8", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(columns)
        writer.writerows(rows)
    return path


def _upload(client: ApiClient, url: str, path: Path) -> httpx.Response:
    return client.post(url, files={"file": (path.name, path.read_bytes(), "text/csv")})


def _count(db: psycopg.Connection, sql: str, *params: Any) -> int:
    with db.cursor() as cur:
        cur.execute(sql, params)
        return cur.fetchone()[0]


def _items_with_prefix(db: psycopg.Connection, prefix: str) -> int:
    return _count(db, "SELECT count(*) FROM bc_item WHERE item_cd LIKE %s", f"{prefix}%")


def _error_rows(errors: list[dict[str, Any]]) -> list[int]:
    return sorted(e["row"] for e in errors)


@pytest.mark.api
@pytest.mark.ts("MM-TS-016")
@pytest.mark.br("MM-BR-801")
@pytest.mark.br("MM-BR-804")
@pytest.mark.br("MM-BR-825")
@pytest.mark.br("MM-BR-826")
@pytest.mark.br("MM-BR-827")
@pytest.mark.br("MM-BR-828")
@pytest.mark.br("MM-BR-852")
@pytest.mark.br("MM-BR-859")
@pytest.mark.br("MM-BR-860")
@pytest.mark.br("MM-BR-861")
@pytest.mark.br("MM-BR-862")
@pytest.mark.br("SD-BR-302")
@pytest.mark.br("SD-BR-314")
@pytest.mark.br("SD-BR-315")
@pytest.mark.br("SD-BR-316")
@pytest.mark.br("SD-BR-317")
def test_master_uploads_check_like_the_screen_and_save_all_rows_or_none(
    api: ApiClient,
    db: psycopg.Connection,
    settings: Settings,
    error_lang: ApiClient,
    run_id: str,
    base_codes: dict[str, list[str]],
    tmp_path: Path,
):
    key = unique_key(run_id)
    item_prefix = f"UP{key}"
    item_class = base_codes["ITEM_CLASS"][0]
    rep = base_codes["SALES_REP"][0]
    kr = settings.country == "KR"

    # Prerequisite data: the files of the scenario
    name_100 = _text(key, 100)
    name_101 = _text(key, 101)
    row_a = [f"{item_prefix}A", name_100, ITEM_TYPE, UNIT, item_class, PRICE_A]
    row_b = [f"{item_prefix}B", "name b", ITEM_TYPE, UNIT, item_class, PRICE_B]
    row_c = [f"{item_prefix}C", name_101, ITEM_TYPE, UNIT, item_class, PRICE_A]
    # A lower case code is refused, not changed to upper case, as on the item screen (MM-BR-801)
    row_d = [f"{item_prefix}D".lower(), "name d", ITEM_TYPE, UNIT, item_class, PRICE_B]
    f1 = _csv(tmp_path, "f1.csv", ITEM_COLUMNS, [row_a, row_b])
    f2 = _csv(tmp_path, "f2.csv", ITEM_COLUMNS, [row_a, row_b, row_c, row_d])
    f3 = _csv(tmp_path, "f3.csv", [*ITEM_COLUMNS, UNKNOWN_COLUMN], [[*row_a, 1], [*row_b, 1]])

    vendor_a = f"  vendor {key} a "
    vendor_b = _text(f"{key}V", 100, "V")
    phone_30 = ("1234567890" * 3)[:30]
    phone_25 = ("1234567890" * 3)[:25]
    vendor_columns = [*VENDOR_COLUMNS, KR_PARTY_COLUMN] if kr else VENDOR_COLUMNS
    vendor_rows = [[vendor_a, phone_30, ZIP], [vendor_b, phone_25, ZIP]]
    v1 = _csv(tmp_path, "v1.csv", vendor_columns, [r + [KR_PARTY] if kr else r for r in vendor_rows])

    customer_a = _text(key.lower(), 100, "x")
    customer_b = f"c {key} b"
    customer_columns = [*CUSTOMER_COLUMNS, KR_PARTY_COLUMN] if kr else CUSTOMER_COLUMNS
    ship_name = f"ship {key}"
    c1_rows = [
        [customer_a, ship_name, phone_25, rep, ZIP, NO_TAX],
        [customer_b, ship_name, "0101234567", rep, ZIP, NO_TAX],
    ]
    c2_rows = [c1_rows[0], [customer_a, *c1_rows[1][1:]]]
    c1 = _csv(tmp_path, "c1.csv", customer_columns, [r + [KR_PARTY] if kr else r for r in c1_rows])
    c2 = _csv(tmp_path, "c2.csv", customer_columns, [r + [KR_PARTY] if kr else r for r in c2_rows])

    # 1. Check F2: 4 rows, the 101-character name on row 3 and the lower case code on row 4; nothing is saved
    check = expect(_upload(error_lang, ITEM_UPLOADS + VALIDATE, f2), 200)
    assert check["rowCount"] == F2_ROW_COUNT
    errors = {e["row"]: (e["column"].lower(), e["reason"]) for e in check["errors"]}
    assert errors == F2_ERRORS, check["errors"]
    assert _items_with_prefix(db, item_prefix) == 0

    # 2. Save F2: refused as a whole, the two good rows are not saved either
    problem = expect_problem(_upload(error_lang, ITEM_UPLOADS, f2), 400, ITEM_ROW_ERRORS)
    assert _error_rows(problem["errors"]) == sorted(F2_ERRORS)
    assert _items_with_prefix(db, item_prefix) == 0

    # 3. Check F3: onhandQty is an unknown column, so the file cannot be read (stock is not uploaded with items)
    problem = expect_problem(_upload(error_lang, ITEM_UPLOADS + VALIDATE, f3), 400, ITEM_FILE_ERROR)
    assert UNKNOWN_COLUMN in [str(a) for a in problem["args"]]

    # 4. Save F1
    assert expect(_upload(api, ITEM_UPLOADS, f1), 200)["createdCount"] == CREATED

    # 5. Both items: the 100-character name kept, no stock, cost = purchase price
    listed = expect(api.get(ITEMS, params={"itemCd": item_prefix}), 200)["items"]
    by_code = {item["itemCd"]: item for item in listed}
    assert sorted(by_code) == [f"{item_prefix}A", f"{item_prefix}B"]
    item_a, item_b = by_code[f"{item_prefix}A"], by_code[f"{item_prefix}B"]
    assert item_a["itemName"] == name_100
    for item, price in ((item_a, PRICE_A), (item_b, PRICE_B)):
        assert dec(item["onhandQty"]) == 0
        assert dec(item["mvgCost"]) == price
    moves = _count(db, "SELECT count(*) FROM mm_goods_movement WHERE item_id IN (%s, %s)", item_a["id"], item_b["id"])
    assert moves == 0

    # 6. F1 again: both rows are items that exist, nothing is saved
    problem = expect_problem(_upload(error_lang, ITEM_UPLOADS, f1), 400, ITEM_ROW_ERRORS)
    assert len(problem["errors"]) == CREATED
    assert all(e["reason"] for e in problem["errors"])
    assert _items_with_prefix(db, item_prefix) == CREATED

    # 7. Save V1
    assert expect(_upload(api, VENDOR_UPLOADS, v1), 200)["createdCount"] == CREATED

    # 8. The vendor name trimmed and in upper case, the 30-character phone kept
    expected_vendor = f"VENDOR {key} A"
    vendors = expect(api.get(VENDORS, params={"vName": expected_vendor}), 200)["items"]
    found = [v for v in vendors if v["vName"] == expected_vendor]
    assert len(found) == 1, [v["vName"] for v in vendors]
    assert found[0]["phone1"] == phone_30

    # 9. Check C2: row 3 repeats a name of the file; no customer is saved
    check = expect(_upload(error_lang, CUSTOMER_UPLOADS + VALIDATE, c2), 200)
    assert _error_rows(check["errors"]) == [CUSTOMER_DUPLICATE_ROW], check["errors"]
    assert all(e["reason"] for e in check["errors"])
    names = (customer_a.upper(), customer_b.upper())
    assert _count(db, "SELECT count(*) FROM bc_customer WHERE c_name IN (%s, %s)", *names) == 0

    # 10. Save C1: the 100-character name is saved in upper case
    assert expect(_upload(api, CUSTOMER_UPLOADS, c1), 200)["createdCount"] == CREATED
    assert _count(db, "SELECT count(*) FROM bc_customer WHERE c_name = %s", customer_a.upper()) == 1
