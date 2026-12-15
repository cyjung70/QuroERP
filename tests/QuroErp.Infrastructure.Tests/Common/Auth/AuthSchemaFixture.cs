using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Common.Auth;

/// <summary>
/// 마이그레이션(Schema·Seed)이 끝난 템플릿 DB를 복사한 임시 DB(t_&lt;guid&gt;)에 AddInfrastructure로 서비스를 구성한다.
/// 끝나면 그 DB를 지운다.
/// </summary>
public sealed class AuthSchemaFixture : IDisposable
{
    public AuthSchemaFixture()
    {
        if (string.IsNullOrWhiteSpace(TestDatabase.ConnectionString))
        {
            return;
        }

        // A copy of the migrated template database, not a new migration per collection
        Database = TemplateDatabase.Clone();
        Schema = TemplateDatabase.Schema;
        ConnectionString = TemplateDatabase.ConnectionString(Database);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{DependencyInjection.ConnectionStringName}"] = ConnectionString,
            })
            .Build();
        Services = new ServiceCollection().AddInfrastructure(configuration).BuildServiceProvider();

        // Like an installation after its company setup: the first company owns the seed rows (TASK-CORE-091). A test that needs
        // a database without a company removes the companies in its own transaction (TestDatabase.RemoveCompaniesSql)
        var companyId = Company.CompanyId;

        // Test data only: the migrated schema has no company_id default (TASK-CORE-104), so the rows the tests write with their
        // own SQL get the first company here. Infrastructure SQL names its company in every INSERT (CORE-088-IT-05), and the
        // Database tests check that an INSERT without a company fails on an installed database
        Execute($"""
            DO $$
            DECLARE t text;
            BEGIN
                FOR t IN SELECT c.table_name FROM information_schema.columns c
                         JOIN information_schema.tables b ON b.table_schema = c.table_schema AND b.table_name = c.table_name
                         WHERE c.table_schema = '{Schema}' AND c.column_name = 'company_id' AND b.table_type = 'BASE TABLE'
                LOOP
                    EXECUTE format('ALTER TABLE %I.%I ALTER COLUMN company_id SET DEFAULT {companyId}', '{Schema}', t);
                END LOOP;
            END
            $$;
            """);
    }

    /// <summary>This fixture's own database t_&lt;guid&gt;, copied from <see cref="TemplateDatabase"/>.</summary>
    public string Database { get; } = "";

    public string Schema { get; } = "";

    public string ConnectionString { get; } = "";

    public ServiceProvider? Services { get; }

    public T Get<T>() where T : notnull => Services!.GetRequiredService<T>();

    /// <summary>The signed-in company of the tests: the schema's first company (made when there is none).</summary>
    public QuroErp.Application.Common.Auth.ICompanyContext Company => new SchemaCompanyContext(ConnectionString);

    public void Dispose()
    {
        Services?.Dispose();
        if (Database.Length > 0)
        {
            TemplateDatabase.Drop(Database);
        }
    }

    // Schema는 고정값 public이다 (외부 입력 아님)
    private void Execute(string sql)
    {
        using var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }
}

[CollectionDefinition(Name)]
public sealed class AuthSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "AuthSchema";
}
