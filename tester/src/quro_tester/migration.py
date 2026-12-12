"""Shared values and read helpers of the migration checks (tester/docs/scenarios/migration/MG-TS-001~004).

The migration checks run on a migration test DB only (`-m migration`): Schema, Seed, company country, then the migration
load. They read the DB with the read-only `db` fixture. Table names come from the constants below, never from input.
"""

from __future__ import annotations

from typing import Any

import psycopg
from psycopg import sql
from psycopg.rows import dict_row

MIGRATION_COUNTRY = "US"
COMPANY_CODE = "MAIN"

# Audit user of the Seed and of the company basic data copied from it (Schema 0431: "Seed rows are the rows written by
# 'system'"). Migration rows keep the AS IS audit user, or 'migration' when the AS IS table had none (database.md).
SEED_USER = "system"
MIGRATION_USER = "migration"

# MG-TS-001 "이관 건수": rows of the migration file per TO BE table
MIGRATED_ROWS: dict[str, int] = {
    "bc_company": 1,
    "bc_exchange_rate": 42,
    "sys_code_major": 23,
    "sys_code_minor": 232,
    "sys_code_major_translation": 23,
    "sys_code_minor_translation": 232,
    "sys_role": 5,
    "sys_ui_setting": 6,
    "sd_discount_rate": 12,
    "sys_menu": 72,
    "sys_role_menu": 210,
    "sys_app_user": 2,
    "sys_user_login_log": 1495,
    "sd_sales_order_closing": 11,
    "bc_warehouse": 1,
}

# MG-TS-002 step 1: the migrated Major codes and their Minor code counts (23 Majors, 232 Minors)
MAJOR_MINOR_COUNTS: dict[str, int] = {
    "AP_PAYMENT_METHOD": 5,
    "AR_PAYMENT_METHOD": 7,
    "CART_NO": 5,
    "CREDIT_MEMO_STATUS": 4,
    "DEPARTMENT": 2,
    "DISCOUNT_STATUS": 14,
    "DISPLAY_OPTIONS": 3,
    "FREIGHT_CHARGE": 5,
    "GRADE": 32,
    "INVENTORY_ADJUST": 2,
    "INVOICE_STATUS": 4,
    "ITEM_CLASS": 32,
    "ITEM_TYPE": 3,
    "OFFSET": 11,
    "PLATING": 2,
    "PO_STATUS": 3,
    "SALES_REP": 15,
    "SHIPMENT_VIA": 6,
    "SO_STATUS": 3,
    "STATE": 51,
    "TERMS": 13,
    "UNIT": 7,
    "VALID_FLAG": 3,
}

# MG-TS-002 step 4
ROLE_CODES = frozenset({"admin", "manager", "poweruser", "salesman", "srep"})

# Tables the load merges by business key with rows already there (Seed codes, translations and roles, the installed
# company, the Schema default warehouse): the row count is |keys before ∪ file keys|, at least the file row count
MERGED_TABLES = frozenset(
    {
        "sys_code_major",
        "sys_code_minor",
        "sys_code_major_translation",
        "sys_code_minor_translation",
        "sys_role",
        "bc_company",
        "bc_warehouse",
    }
)

# Rows of the migration file in a table the Seed or the test run also writes: the Seed screen menus and role menus are
# written by SEED_USER, and the session login of the run adds login log rows. Other tables count every row.
MIGRATED_ROW_FILTER: dict[str, sql.Composable] = {
    "sys_menu": sql.SQL("created_by <> {}").format(sql.Literal(SEED_USER)),
    "sys_role_menu": sql.SQL("created_by <> {}").format(sql.Literal(SEED_USER)),
    "sys_user_login_log": sql.SQL("created_by = {}").format(sql.Literal(MIGRATION_USER)),
}


def scalar(db: psycopg.Connection, query: str | sql.Composable, *params: Any) -> Any:
    with db.cursor() as cur:
        cur.execute(query, params or None)
        row = cur.fetchone()
    return None if row is None else row[0]


def rows(db: psycopg.Connection, query: str | sql.Composable, *params: Any) -> list[dict[str, Any]]:
    with db.cursor(row_factory=dict_row) as cur:
        cur.execute(query, params or None)
        return cur.fetchall()


def table_count(db: psycopg.Connection, table: str, where: sql.Composable | None = None) -> int:
    query = sql.SQL("SELECT count(*) FROM {}").format(sql.Identifier(table))
    if where is not None:
        query = sql.SQL("{} WHERE {}").format(query, where)
    return scalar(db, query)


def migrated_count(db: psycopg.Connection, table: str) -> int:
    """Rows of the table that came from the migration file (MIGRATED_ROW_FILTER), or every row."""
    return table_count(db, table, MIGRATED_ROW_FILTER.get(table))


def company_id(db: psycopg.Connection) -> int | None:
    return scalar(db, "SELECT id FROM bc_company WHERE company_code = %s", COMPANY_CODE)
