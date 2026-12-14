"""MG-TS-004: migrated users, menu permissions, login history, sequences and audit columns.

Read only (db fixture SELECT). Runs only on the migration test DB (`-m migration`), never in CI. User IDs, password
hashes and IP addresses stay in the DB: the queries return counts only, so no value reaches an assert message, a log or
the report.
"""

from __future__ import annotations

import psycopg
import pytest
from psycopg import sql

from quro_tester.migration import MIGRATED_ROWS, MIGRATION_USER, SEED_USER, rows, scalar, table_count

USERS = 2

# Step 1: each condition counts the users that meet it. A valid hash is ASP.NET Core Identity PasswordHasher V3:
# marker 0x01, then PRF 2 (HMACSHA512), iteration count and salt length as big-endian 32-bit numbers, salt, subkey
USERS_SQL = """
WITH d AS (
    SELECT userid, must_change_password, failed_count,
           CASE WHEN password_hash ~ '^[A-Za-z0-9+/]+={0,2}$' AND mod(length(password_hash), 4) = 0
                THEN decode(password_hash, 'base64') END AS h
    FROM sys_app_user
), u AS (
    SELECT userid, must_change_password, failed_count, CASE WHEN length(h) > 13 THEN h END AS h FROM d
), v AS (
    SELECT u.*,
           ('x' || encode(substring(h FROM 2 FOR 4), 'hex'))::bit(32)::bigint AS prf,
           ('x' || encode(substring(h FROM 6 FOR 4), 'hex'))::bit(32)::bigint AS iterations,
           ('x' || encode(substring(h FROM 10 FOR 4), 'hex'))::bit(32)::bigint AS salt_length
    FROM u
)
SELECT count(*) AS users,
       count(*) FILTER (WHERE userid = lower(btrim(userid))) AS normalized_ids,
       count(*) FILTER (WHERE must_change_password) AS must_change,
       count(*) FILTER (WHERE failed_count = 0) AS no_failures,
       count(*) FILTER (WHERE get_byte(h, 0) = 1 AND prf = 2 AND iterations = 100000 AND salt_length > 0
                          AND length(h) > 13 + salt_length) AS v3_hashes
FROM v
"""
USERS_EXPECTED = {
    "users": USERS,
    "normalized_ids": USERS,
    "must_change": USERS,
    "no_failures": USERS,
    "v3_hashes": USERS,
}

# Step 2: menus of the migration file (the Seed screen menus are written by SEED_USER)
MENUS_SQL = """
SELECT type, count(*) AS n, count(*) FILTER (WHERE valid_flag = 'Y') AS in_use
FROM sys_menu
WHERE created_by <> %s
GROUP BY type
"""
MENU_TYPES = {"P": 60, "M": 9, "U": 3}

# Step 3: role menus of the migration file per role; Full Access is full_access = 'Y', anything else is read only
ROLE_MENUS_SQL = """
SELECT r.role_code, count(rm.id) AS n
FROM sys_role r
LEFT JOIN sys_role_menu rm ON rm.role_id = r.id AND rm.created_by <> %s
GROUP BY r.role_code
"""
ACCESS_SQL = """
SELECT count(*) FILTER (WHERE full_access = 'Y') AS full_access,
       count(*) FILTER (WHERE full_access IS DISTINCT FROM 'Y') AS read
FROM sys_role_menu
WHERE created_by <> %s
"""
ROLE_MENUS = {"poweruser": 72, "manager": 58, "salesman": 41, "admin": 39, "srep": 0}
ACCESS = {"full_access": 207, "read": 3}

# Step 4: the migrated login history (rows the migration wrote; the session login of this run adds its own)
LOGIN_LOG_SQL = """
SELECT count(*) AS n,
       count(*) FILTER (WHERE event_type = 'LOGIN_OK') AS login_ok,
       count(*) FILTER (WHERE success) AS succeeded,
       count(*) FILTER (WHERE app_user_id IN (SELECT id FROM sys_app_user)) AS known_user
FROM sys_user_login_log
WHERE created_by = %s
"""
LOGIN_LOGS = 1495
LOGIN_LOG_EXPECTED = {"n": LOGIN_LOGS, "login_ok": LOGIN_LOGS, "succeeded": LOGIN_LOGS, "known_user": LOGIN_LOGS}

MIGRATED_TABLES = sorted(MIGRATED_ROWS)


def _next_id(db: psycopg.Connection, table: str) -> int:
    """The value the id sequence of the table gives next (needs SELECT on the sequence)."""
    seq = scalar(db, "SELECT pg_get_serial_sequence(%s, 'id')", table)
    assert seq is not None, f"{table}: id has no sequence"
    query = sql.SQL("SELECT last_value, is_called FROM {}").format(sql.Identifier(*seq.split(".")))
    found = rows(db, query)[0]
    return found["last_value"] + 1 if found["is_called"] else found["last_value"]


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-004")
@pytest.mark.br("BC-BR-009")
@pytest.mark.br("BC-BR-121")
@pytest.mark.br("BC-BR-123")
def test_migrated_users_normalized_must_change_password_v3_hash(db):
    # 1. Counts per condition only
    assert rows(db, USERS_SQL) == [USERS_EXPECTED]


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-004")
def test_migrated_menus_by_type_all_in_use(db):
    # 2
    found = rows(db, MENUS_SQL, SEED_USER)
    assert {r["type"]: r["n"] for r in found} == MENU_TYPES
    assert sum(r["in_use"] for r in found) == sum(MENU_TYPES.values())


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-004")
def test_migrated_role_menus_per_role_and_access(db):
    # 3. 210 role menus: Full Access 207, read only 3
    assert {r["role_code"]: r["n"] for r in rows(db, ROLE_MENUS_SQL, SEED_USER)} == ROLE_MENUS
    assert rows(db, ACCESS_SQL, SEED_USER) == [ACCESS]


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-004")
@pytest.mark.br("BC-BR-016")
def test_migrated_login_history_successful_logins_of_migrated_users(db):
    # 4
    assert rows(db, LOGIN_LOG_SQL, MIGRATION_USER) == [LOGIN_LOG_EXPECTED]


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-004")
@pytest.mark.parametrize("table", MIGRATED_TABLES)
def test_id_sequence_after_migration_above_max_id(db, table):
    # 5. The first row an API saves after the migration gets a free id
    max_id = scalar(db, sql.SQL("SELECT coalesce(max(id), 0) FROM {}").format(sql.Identifier(table)))
    assert _next_id(db, table) > max_id, f"{table}: id sequence not set after the migration"


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-004")
@pytest.mark.parametrize("table", MIGRATED_TABLES)
def test_migrated_rows_have_audit_columns(db, table):
    # 6
    where = sql.SQL("created_at IS NULL OR created_by IS NULL")
    assert table_count(db, table, where) == 0, f"{table}: rows without created_at or created_by"
