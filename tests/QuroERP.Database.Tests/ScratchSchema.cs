using Npgsql;
using QuroErp.Tests.Common;

namespace QuroERP.Database.Tests;

/// <summary>
/// A new database where Schema scripts are applied one by one, to run a script on existing rows. The Schema scripts before a
/// given script come from a copied template (<see cref="TestTemplates"/>) when they are the first thing applied, instead of
/// running them again for each test.
/// </summary>
internal sealed class ScratchSchema : IDisposable
{
    private string? _database;
    private NpgsqlConnection? _connection;

    /// <summary>The Schema scripts before <paramref name="script"/> (file names compare in ordinal order).</summary>
    public void ApplySchemaScriptsBefore(string script)
    {
        var names = DatabaseMigrator.ScriptNames("Schema").TakeWhile(n => string.CompareOrdinal(n, script) < 0).ToList();
        if (_database is null)
        {
            var scripts = names.Select(n => ("Schema", n)).ToList();
            _database = TestTemplates.Clone(TestDatabase.ConnectionString!, "schema-before", scripts, connectionString =>
            {
                using var build = new NpgsqlConnection(connectionString);
                build.Open();
                foreach (var name in names)
                {
                    Apply(build, "Schema", name);
                }
            });
            return;
        }

        foreach (var name in names)
        {
            ApplySchemaScript(name);
        }
    }

    /// <summary>Runs the script in one transaction, as DbUp does.</summary>
    public void ApplySchemaScript(string name) => ApplyScript("Schema", name);

    /// <summary>Runs a Schema, Seed or Demo script in one transaction, as DbUp does.</summary>
    public void ApplyScript(string folder, string name) => Apply(Connection, folder, name);

    public void Execute(string sql)
    {
        using var command = new NpgsqlCommand(sql, Connection);
        command.ExecuteNonQuery();
    }

    public List<string> Rows(string sql)
    {
        using var command = new NpgsqlCommand(sql, Connection);
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
        {
            rows.Add(reader.GetString(0));
        }
        return rows;
    }

    public void Dispose()
    {
        _connection?.Dispose();
        if (_database is not null)
        {
            TestTemplates.Drop(TestDatabase.ConnectionString!, _database);
        }
    }

    // An empty database when no template was copied first
    private NpgsqlConnection Connection
    {
        get
        {
            if (_connection is not null)
            {
                return _connection;
            }

            _database ??= TestTemplates.CreateEmpty(TestDatabase.ConnectionString!);
            _connection = new NpgsqlConnection(TestTemplates.ConnectionString(TestDatabase.ConnectionString!, _database));
            _connection.Open();
            return _connection;
        }
    }

    private static void Apply(NpgsqlConnection connection, string folder, string name)
    {
        using var stream = typeof(DatabaseMigrator).Assembly.GetManifestResourceStream(DatabaseMigrator.ResourcePrefix(folder) + name)!;
        using var reader = new StreamReader(stream);
        using var transaction = connection.BeginTransaction();
        using (var command = new NpgsqlCommand(reader.ReadToEnd(), connection, transaction))
        {
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }
}
