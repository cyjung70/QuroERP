using FluentAssertions;
using Npgsql;

namespace QuroERP.Database.Tests;

/// <summary>
/// 0423_company_code (TASK-CORE-083): the existing company gets the code MAIN and existing API keys get the existing company
/// (BC-BR-301, security.md). Real PostgreSQL; each test works in its own schema.
/// </summary>
public class CompanyCodeMigrationTests
{
    private const string Script = "0423_company_code.sql";

    [DatabaseFact, Trait("Id", "CORE-083-IT-07"), Trait("Rule", "BC-BR-301")]
    public void ExistingCompanyAndApiKeys_AreFilled_AndTheCodeIsUnique()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);
        schema.Execute("""
            INSERT INTO bc_company (id, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES (5, 'Quro', 'KR', 'KRW', 'ko', 'Asia/Seoul', 't', 't');
            INSERT INTO sys_role (id, role_code, created_by, updated_by) VALUES (1, 'manager', 't', 't');
            INSERT INTO sys_api_client (client_code, key_hash, role_id, created_by, updated_by) VALUES ('edi', 'hash', 1, 't', 't');
            """);

        schema.ApplySchemaScript(Script);

        schema.Rows("SELECT concat_ws(' ', id, company_code) FROM bc_company").Should().Equal("5 MAIN");
        schema.Rows("SELECT concat_ws(' ', client_code, company_id) FROM sys_api_client").Should().Equal("edi 5");
        var duplicate = () => schema.Execute("""
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('MAIN', 'Other', 'US', 'USD', 'en', 'UTC', 't', 't')
            """);
        duplicate.Should().Throw<PostgresException>().Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
    }

    [DatabaseFact, Trait("Id", "CORE-083-IT-08")]
    public void NoCompany_RunsWithoutRows()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);

        schema.ApplySchemaScript(Script);

        schema.Rows("SELECT count(*)::text FROM bc_company").Should().Equal("0");
    }
}
