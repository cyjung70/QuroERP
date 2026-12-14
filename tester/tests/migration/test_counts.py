"""MG-TS-001: migrated row counts, tables that start empty, the default warehouse and no inventory setting.

Read only (db fixture SELECT). Runs only on the migration test DB (`-m migration`), never in CI.
"""

from __future__ import annotations

import psycopg
import pytest
from psycopg import sql

from quro_tester.migration import (
    COMPANY_CODE,
    MAJOR_MINOR_COUNTS,
    MERGED_TABLES,
    MIGRATED_ROWS,
    ROLE_CODES,
    migrated_count,
    rows,
    table_count,
)

# 2단계 "빈 상태": business data that starts empty (cart and customer opening balance are expected rejections)
EMPTY_TABLES = (
    "bc_customer",
    "bc_vendor",
    "bc_item",
    "bc_sales_price",
    "bc_purchase_price",
    "bc_cart_item",
    "sd_customer_opening_balance",
    "sd_sales_order",
    "sd_shipment",
    "sd_sales_invoice",
    "sd_ar_receipt",
    "sd_cm_apply",
    "mm_purchase_order",
    "mm_goods_receipt",
    "mm_supplier_invoice",
    "mm_goods_movement",
    "mm_onhand",
    "mm_monthly_inventory",
    "mm_ap_payment",
)

# Business keys of the migration file known from the scenario documents, for the merged tables
FILE_KEYS: dict[str, tuple[str, frozenset[str]]] = {
    "sys_code_major": ("major_code", frozenset(MAJOR_MINOR_COUNTS)),
    "sys_role": ("role_code", ROLE_CODES),
    "bc_company": ("company_code", frozenset({COMPANY_CODE})),
    "bc_warehouse": ("warehouse_code", frozenset({"MAIN"})),
}

DEFAULT_WAREHOUSE = {"warehouse_code": "MAIN", "warehouse_name": "Main", "is_default": True, "use_yn": True}


def _keys(db: psycopg.Connection, table: str, column: str) -> set[str]:
    query = sql.SQL("SELECT {} AS k FROM {}").format(sql.Identifier(column), sql.Identifier(table))
    return {r["k"] for r in rows(db, query)}


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-001")
@pytest.mark.br("BC-BR-301")
@pytest.mark.parametrize(("table", "expected"), sorted(MIGRATED_ROWS.items()))
def test_migrated_table_row_count_matches_migration_file(db, table, expected):
    # 1. A merged table keeps the rows already there: at least the file rows, and every known file key is there
    if table in MERGED_TABLES:
        assert table_count(db, table) >= expected, f"{table}: fewer rows than the migration file ({expected})"
        if table in FILE_KEYS:
            column, keys = FILE_KEYS[table]
            missing = keys - _keys(db, table, column)
            assert not missing, f"{table}: migration file keys missing: {sorted(missing)}"
    else:
        assert migrated_count(db, table) == expected, f"{table}: migrated row count"


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-001")
@pytest.mark.br("BC-BR-301")
@pytest.mark.parametrize("table", EMPTY_TABLES)
def test_business_table_not_migrated_starts_empty(db, run_id, table):
    # 2. Rows are a failure. The items MG-TS-003 step 5 makes in this run (item code starts with run_id) do not count
    where = None
    if table == "bc_item":
        where = sql.SQL("item_cd NOT LIKE {}").format(sql.Literal(f"{run_id}%"))
    assert table_count(db, table, where) == 0, f"{table}: rows in a table that starts empty"


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-001")
@pytest.mark.br("MM-BR-702")
def test_default_warehouse_is_the_only_warehouse(db):
    # 3
    found = rows(db, "SELECT warehouse_code, warehouse_name, is_default, use_yn FROM bc_warehouse")
    assert found == [DEFAULT_WAREHOUSE]


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-001")
@pytest.mark.br("MM-BR-003")
def test_inventory_setting_not_migrated_negative_stock_deny(db):
    # 4. No setting row: the negative stock mode is DENY
    assert table_count(db, "mm_inventory_setting") == 0
