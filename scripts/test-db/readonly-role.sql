-- Read-only role of the Tester on the test DB (tester/docs/architecture.md "테스트 DB", TASK-CORE-012).
-- Run with psql by the owner of the tables after the migration, with -v readonly_password=<password>.
-- The role reads tables and sequences (sequence values after migration) and nothing else; every session is read-only.

-- Stops (ON_ERROR_STOP) unless the DB name ends with _test
DO $$
BEGIN
    IF right(current_database(), 5) <> '_test' THEN
        RAISE EXCEPTION 'Not a test DB: %. The name must end with _test', current_database();
    END IF;
END
$$;

CREATE ROLE quro_readonly LOGIN PASSWORD :'readonly_password';
ALTER ROLE quro_readonly SET default_transaction_read_only = on;

SELECT format('GRANT CONNECT ON DATABASE %I TO quro_readonly', current_database()) \gexec
GRANT USAGE ON SCHEMA public TO quro_readonly;
GRANT SELECT ON ALL TABLES IN SCHEMA public TO quro_readonly;
GRANT SELECT ON ALL SEQUENCES IN SCHEMA public TO quro_readonly;
