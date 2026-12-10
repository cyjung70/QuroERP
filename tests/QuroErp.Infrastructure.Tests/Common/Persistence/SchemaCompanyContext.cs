using Npgsql;
using QuroErp.Application.Common.Auth;

namespace QuroErp.Infrastructure.Tests.Common.Persistence;

/// <summary>
/// The signed-in company of a test: the first company of the test schema. A schema without a company gets one, because rows
/// written with the company (document number counters, TASK-CORE-089) need it. Like the first company of an installation
/// (CompanySetup), the first company owns every row without a company, so the seed rows pass the company condition
/// (TASK-CORE-091). A test may add the first company itself without that, so the rows are given whenever seed rows still
/// have none. Rows an open transaction holds are skipped, so a test that reads the company inside its transaction never
/// waits for itself. Read on every use, so a test that adds or removes companies is followed.
/// </summary>
public sealed class SchemaCompanyContext(string connectionString) : ICompanyContext
{
    private const string FirstCompany = """
        DO $$
        DECLARE
            first_id bigint;
            t text;
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM bc_company) THEN
                INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
                VALUES ('MAIN', 'Quro', 'US', 'USD', 'en', 'UTC', 'test', 'test');
            END IF;
            SELECT min(id) INTO first_id FROM bc_company;
            IF EXISTS (SELECT 1 FROM bc_warehouse WHERE company_id IS NULL)
               OR EXISTS (SELECT 1 FROM sys_code_major WHERE company_id IS NULL)
               OR EXISTS (SELECT 1 FROM mm_inventory_setting WHERE company_id IS NULL) THEN
                FOR t IN SELECT c.table_name FROM information_schema.columns c
                         JOIN information_schema.tables b ON b.table_schema = c.table_schema AND b.table_name = c.table_name
                         WHERE c.table_schema = current_schema() AND c.column_name = 'company_id' AND b.table_type = 'BASE TABLE'
                LOOP
                    EXECUTE format(
                        'UPDATE %I SET company_id = %s WHERE ctid IN (SELECT ctid FROM %I WHERE company_id IS NULL FOR UPDATE SKIP LOCKED)',
                        t, first_id, t);
                END LOOP;
            END IF;
        END
        $$;
        SELECT min(id) FROM bc_company;
        """;

    public long CompanyId
    {
        get
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();
            using var command = new NpgsqlCommand(FirstCompany, connection);
            return (long)command.ExecuteScalar()!;
        }
    }
}
