using Npgsql;
using QuroErp.Application.Common.Auth;

namespace QuroErp.Infrastructure.Tests.Common.Persistence;

/// <summary>
/// The signed-in company of a test: the first company of the test schema. A schema without a company gets one, because rows
/// written with the company (document number counters, TASK-CORE-089) need it. Read on every use, so a test that adds or
/// removes companies is followed.
/// </summary>
public sealed class SchemaCompanyContext(string connectionString) : ICompanyContext
{
    private const string FirstCompany = """
        INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
        SELECT 'MAIN', 'Quro', 'US', 'USD', 'en', 'UTC', 'test', 'test' WHERE NOT EXISTS (SELECT 1 FROM bc_company)
        ON CONFLICT (company_code) DO NOTHING;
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
