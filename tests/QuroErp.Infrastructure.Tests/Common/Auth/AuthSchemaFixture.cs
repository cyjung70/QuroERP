using DbUp.Engine.Output;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using QuroERP.Database;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Tests.Common;

namespace QuroErp.Infrastructure.Tests.Common.Auth;

/// <summary>
/// 임시 스키마(t_&lt;guid&gt;)에 QuroERP.Database 마이그레이션(Schema·Seed)을 적용하고 AddInfrastructure로 서비스를 구성한다.
/// 끝나면 스키마를 지운다.
/// </summary>
public sealed class AuthSchemaFixture : IDisposable
{
    public AuthSchemaFixture()
    {
        if (string.IsNullOrWhiteSpace(TestDatabase.ConnectionString))
        {
            return;
        }

        Schema = $"t_{Guid.NewGuid():N}";
        ConnectionString = new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString) { SearchPath = Schema }.ToString();
        Execute($"CREATE SCHEMA {Schema}");
        var result = SchemaLock.Upgrade(ConnectionString, includeDemo: false, Schema, new NoOpUpgradeLog());
        if (!result.Successful)
        {
            throw new InvalidOperationException($"마이그레이션 실패: {result.ErrorScript?.Name}", result.Error);
        }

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

    public string Schema { get; } = "";

    public string ConnectionString { get; } = "";

    public ServiceProvider? Services { get; }

    public T Get<T>() where T : notnull => Services!.GetRequiredService<T>();

    /// <summary>The signed-in company of the tests: the schema's first company (made when there is none).</summary>
    public QuroErp.Application.Common.Auth.ICompanyContext Company => new SchemaCompanyContext(ConnectionString);

    public void Dispose()
    {
        Services?.Dispose();
        if (Schema.Length > 0)
        {
            SchemaLock.DropSchema(TestDatabase.ConnectionString!, Schema);
        }
    }

    // Schema는 이 클래스가 만든 t_<guid> 값만 쓴다 (외부 입력 아님)
    private static void Execute(string sql)
    {
        using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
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
