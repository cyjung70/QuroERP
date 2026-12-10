-- End of the company key transition (TASK-CORE-104, TASK-CORE-102, database.md "회사 키"): company_id has no default, and the
-- function sys_default_company_id() of schema script 0424 is dropped. Every INSERT names its company from now on.
-- It is a Seed script, not a Schema script, because the Seed scripts up to 0743 still rely on the default, and every Schema
-- script runs before the Seed scripts on a new database.
-- company_id becomes NOT NULL through sys_enforce_company_key(), so an INSERT without a company fails. The migration tool calls
-- it after Schema, Seed and Demo, and --set-country calls it after the first company took over the rows without a company. A
-- new installation has no company yet: its Seed and Demo rows stay without one until --set-country.
-- An applied script is not changed. Later changes go into a new script.

DO $$
DECLARE
    v_table text;
BEGIN
    -- Table names come from the catalog of this schema, not from input
    FOR v_table IN
        SELECT c.table_name::text FROM information_schema.columns c
        JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name AND t.table_type = 'BASE TABLE'
        WHERE c.table_schema = current_schema() AND c.column_name = 'company_id' AND c.column_default IS NOT NULL
        ORDER BY c.table_name
    LOOP
        EXECUTE format('ALTER TABLE %I ALTER COLUMN company_id DROP DEFAULT', v_table);
    END LOOP;
END
$$;

DROP FUNCTION IF EXISTS sys_default_company_id();

-- Once the database has a company, every company_id is NOT NULL. Rows without a company go to the first company first, as
-- --set-country does: rows a Demo script wrote without a company in the same run (Demo 0922 runs earlier Demo scripts again).
-- Only columns still NULL-able are changed, so a later run changes nothing. Without a company it does nothing.
CREATE FUNCTION sys_enforce_company_key() RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    v_first bigint := (SELECT min(id) FROM bc_company);
    v_table text;
BEGIN
    IF v_first IS NULL THEN
        RETURN;
    END IF;
    FOR v_table IN
        SELECT c.table_name::text FROM information_schema.columns c
        JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name AND t.table_type = 'BASE TABLE'
        WHERE c.table_schema = current_schema() AND c.column_name = 'company_id' AND c.is_nullable = 'YES'
        ORDER BY c.table_name
    LOOP
        EXECUTE format('UPDATE %I SET company_id = %s WHERE company_id IS NULL', v_table, v_first);
        EXECUTE format('ALTER TABLE %I ALTER COLUMN company_id SET NOT NULL', v_table);
    END LOOP;
END
$$;
