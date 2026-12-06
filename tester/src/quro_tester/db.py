"""Read-only connection to the test DB. Tests only SELECT; data changes go through the API."""

from __future__ import annotations

import psycopg

TEST_DB_SUFFIX = "_test"


class UnsafeDatabaseError(Exception):
    """The connection is not a read-only connection to a test DB. The whole run stops."""


def check_test_db(conn: psycopg.Connection) -> None:
    """Stops unless the DB name ends with _test and the session is read-only (default_transaction_read_only = on)."""
    with conn.cursor() as cur:
        cur.execute("SELECT current_database(), current_setting('transaction_read_only')")
        name, read_only = cur.fetchone()
    if not name.endswith(TEST_DB_SUFFIX):
        raise UnsafeDatabaseError(f"DB {name!r} does not end with {TEST_DB_SUFFIX}: not a test DB")
    if read_only != "on":
        raise UnsafeDatabaseError(f"The connection to {name!r} is not read-only: use the read-only test role")


def connect(conninfo: str) -> psycopg.Connection:
    """Opens the connection with autocommit (each SELECT on its own) and checks it before any test uses it."""
    conn = psycopg.connect(conninfo, autocommit=True)
    try:
        check_test_db(conn)
    except Exception:
        conn.close()
        raise
    return conn
