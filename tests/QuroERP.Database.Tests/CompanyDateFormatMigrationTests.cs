using FluentAssertions;
using Npgsql;

namespace QuroERP.Database.Tests;

/// <summary>
/// 0437_bc_company_date_format_tax_included_default (TASK-BC-054): existing companies get their country's date format and VAT
/// excluded by default (BC-BR-438, BC-BR-550). Real PostgreSQL; each test works in its own schema.
/// </summary>
public class CompanyDateFormatMigrationTests
{
    private const string Script = "0437_bc_company_date_format_tax_included_default.sql";

    [DatabaseFact, Trait("Id", "BC-UC-027-IT-06"), Trait("Rule", "BC-BR-438")]
    public void ExistingCompanies_GetTheCountryDateFormat_AndVatExcluded()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);
        schema.Execute("""
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('USCO', 'Quro US', 'US', 'USD', 'en', 'America/New_York', 't', 't'),
                   ('KRCO', 'Quro KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 't', 't');
            """);

        schema.ApplySchemaScript(Script);

        schema.Rows("SELECT concat_ws(' ', company_code, date_format, tax_included_default) FROM bc_company ORDER BY company_code")
            .Should().Equal("KRCO yyyy-MM-dd f", "USCO MM/dd/yyyy f");
        var unknown = () => schema.Execute("UPDATE bc_company SET date_format = 'yyyy/MM/dd'");
        unknown.Should().Throw<PostgresException>().Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
    }
}
