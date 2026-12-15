using System.Security.Cryptography;
using System.Text;
using DbUp.Engine.Output;
using Npgsql;
using QuroERP.Database;

namespace QuroErp.Infrastructure.Tests.Common.Persistence;

/// <summary>
/// One migrated database (Schema and Seed scripts) that the test fixtures copy with CREATE DATABASE ... TEMPLATE, instead of
/// running every script again for each test collection. The name carries a hash of the scripts, so a script change builds a new
/// template and a template is reused across runs while the scripts stay the same. Test-only.
/// </summary>
public static class TemplateDatabase
{
    /// <summary>The advisory lock key, "QUROTPLT" in ASCII: exclusive to build or remove templates, shared to copy one.</summary>
    private const long Key = 0x5155524F54504C54;

    /// <summary>Changes when the way the template is made changes, so an older template is not reused.</summary>
    private const string Version = "1";

    private const string Prefix = "quro_tpl_";

    private const int WaitSeconds = 600;

    private static readonly Lazy<string> Template = new(Ensure);

    /// <summary>The schema the scripts were applied to in every copy.</summary>
    public const string Schema = "public";

    /// <summary>Makes a new database t_&lt;guid&gt; from the template and returns its name.</summary>
    public static string Clone()
    {
        var template = Template.Value;
        var database = $"t_{Guid.NewGuid():N}";
        WithLock(shared: true, connection => Execute(connection, $"CREATE DATABASE {database} TEMPLATE {template}"));
        return database;
    }

    /// <summary>The connection string of a copy made by <see cref="Clone"/>.</summary>
    public static string ConnectionString(string database) =>
        new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString) { Database = database, SearchPath = Schema }.ToString();

    /// <summary>Drops a copy made by <see cref="Clone"/>. The name is the caller's own t_&lt;guid&gt;, never input.</summary>
    public static void Drop(string database)
    {
        // Pooled idle connections of the copy would block the drop
        using (var pooled = new NpgsqlConnection(ConnectionString(database)))
        {
            NpgsqlConnection.ClearPool(pooled);
        }

        using var connection = OpenAdmin();
        Execute(connection, $"DROP DATABASE IF EXISTS {database} WITH (FORCE)");
    }

    private static string Ensure()
    {
        var name = Prefix + ScriptHash();
        WithLock(shared: false, connection =>
        {
            if (Exists(connection, name))
            {
                return;
            }

            // A build left by a stopped run is never used: the template gets its name only once it is complete
            var build = name + "_build";
            Execute(connection, $"DROP DATABASE IF EXISTS {build} WITH (FORCE)");
            Execute(connection, $"CREATE DATABASE {build}");

            var buildConnection = new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString)
            {
                Database = build,
                SearchPath = Schema,
                Pooling = false,
            }.ToString();
            var result = DatabaseMigrator.Upgrade(buildConnection, includeDemo: false, Schema, new NoOpUpgradeLog());
            if (!result.Successful)
            {
                throw new InvalidOperationException($"Template migration failed: {result.ErrorScript?.Name}", result.Error);
            }

            Execute(connection, $"ALTER DATABASE {build} RENAME TO {name}");
            // No connection may be open on a template while it is copied
            Execute(connection, $"ALTER DATABASE {name} WITH ALLOW_CONNECTIONS false");
            RemoveOlderTemplates(connection, name);
        });
        return name;
    }

    // Templates of earlier scripts. Copies always take the shared lock, so no copy is running while this holds the exclusive one
    private static void RemoveOlderTemplates(NpgsqlConnection connection, string current)
    {
        var older = new List<string>();
        using (var command = new NpgsqlCommand(
            "SELECT datname FROM pg_database WHERE datname LIKE @prefix AND datname <> @current", connection))
        {
            command.Parameters.AddWithValue("prefix", Prefix + "%");
            command.Parameters.AddWithValue("current", current);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                older.Add(reader.GetString(0));
            }
        }

        foreach (var name in older)
        {
            Execute(connection, $"DROP DATABASE IF EXISTS \"{name.Replace("\"", "\"\"")}\" WITH (FORCE)");
        }
    }

    private static string ScriptHash()
    {
        var assembly = typeof(DatabaseMigrator).Assembly;
        using var buffer = new MemoryStream();
        buffer.Write(Encoding.UTF8.GetBytes(Version + "\n"));
        foreach (var folder in new[] { "Schema", "Seed" })
        {
            foreach (var script in DatabaseMigrator.ScriptNames(folder))
            {
                buffer.Write(Encoding.UTF8.GetBytes($"{folder}/{script}\n"));
                using var stream = assembly.GetManifestResourceStream(DatabaseMigrator.ResourcePrefix(folder) + script)!;
                stream.CopyTo(buffer);
                buffer.WriteByte((byte)'\n');
            }
        }
        return Convert.ToHexString(SHA256.HashData(buffer.ToArray()))[..16].ToLowerInvariant();
    }

    private static void WithLock(bool shared, Action<NpgsqlConnection> action)
    {
        using var connection = OpenAdmin();
        var take = shared ? "pg_advisory_lock_shared" : "pg_advisory_lock";
        using (var command = new NpgsqlCommand($"SELECT {take}({Key})", connection) { CommandTimeout = WaitSeconds })
        {
            command.ExecuteNonQuery();
        }

        // Closing the unpooled connection ends the session and so frees the lock
        action(connection);
    }

    // Its own unpooled connection to the configured test database: closing it ends the session
    private static NpgsqlConnection OpenAdmin()
    {
        var builder = new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString) { Pooling = false };
        var connection = new NpgsqlConnection(builder.ToString());
        connection.Open();
        return connection;
    }

    private static bool Exists(NpgsqlConnection connection, string name)
    {
        using var command = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @name)", connection);
        command.Parameters.AddWithValue("name", name);
        return command.ExecuteScalar() is true;
    }

    private static void Execute(NpgsqlConnection connection, string sql)
    {
        using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = WaitSeconds };
        command.ExecuteNonQuery();
    }
}
