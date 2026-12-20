using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Npgsql;
using QuroERP.Database;

namespace QuroErp.Tests.Common;

/// <summary>
/// Prepared databases that tests copy with CREATE DATABASE ... TEMPLATE instead of running the same scripts again for each test.
/// A template is named after a hash of its key and of the scripts it applies, so a script change builds a new one, and one is
/// reused across runs and test projects while its scripts stay the same. Each copy is its own database, so it needs no
/// <see cref="SchemaLock"/>: catalog reads of other databases never see it. Test-only.
/// </summary>
public static class TestTemplates
{
    /// <summary>The advisory lock key, "QUROTPLT" in ASCII: exclusive to build or remove templates, shared to copy one.</summary>
    private const long Key = 0x5155524F54504C54;

    /// <summary>Changes when the way templates are made changes, so an older template is not reused.</summary>
    private const string Version = "2";

    private const string Prefix = "quro_tpl_";

    private const int WaitSeconds = 600;

    /// <summary>Tries of <see cref="Drop"/> while another role's backend is still on the copy (waits 0.25 s, 0.5 s, ... between).</summary>
    private const int DropAttempts = 10;

    /// <summary>Templates not rebuilt for this long belong to older scripts and are removed.</summary>
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(3);

    private static readonly ConcurrentDictionary<string, Lazy<string>> Ready = new();

    /// <summary>The schema the scripts are applied to in every template and copy.</summary>
    public const string Schema = "public";

    /// <summary>
    /// Makes a new database t_&lt;guid&gt; from the template <paramref name="key"/> and returns its name. The first call for a key
    /// in any test process builds the template by calling <paramref name="build"/> with the connection string of an empty
    /// database. <paramref name="scripts"/> names the script files the build applies ("Schema", "Seed" or "Demo" folder and
    /// file name), so the template follows their contents.
    /// </summary>
    public static string Clone(
        string baseConnectionString, string key, IEnumerable<(string Folder, string Name)> scripts, Action<string> build)
    {
        var name = Prefix + Hash(key, scripts);
        var template = Ready.GetOrAdd(name, n => new Lazy<string>(() => Ensure(baseConnectionString, n, build))).Value;
        var database = $"t_{Guid.NewGuid():N}";
        WithLock(baseConnectionString, shared: true, connection =>
            Execute(connection, $"CREATE DATABASE {database} TEMPLATE {template}"));
        return database;
    }

    /// <summary>Makes a new empty database t_&lt;guid&gt; and returns its name.</summary>
    public static string CreateEmpty(string baseConnectionString)
    {
        var database = $"t_{Guid.NewGuid():N}";
        using var connection = OpenAdmin(baseConnectionString);
        Execute(connection, $"CREATE DATABASE {database}");
        return database;
    }

    /// <summary>The connection string of a database made here, with the scripts' schema on the search path.</summary>
    public static string ConnectionString(string baseConnectionString, string database) =>
        new NpgsqlConnectionStringBuilder(baseConnectionString) { Database = database, SearchPath = Schema }.ToString();

    /// <summary>Drops a database made here. The name is the caller's own t_&lt;guid&gt;, never input.</summary>
    public static void Drop(string baseConnectionString, string database)
    {
        // Pooled idle connections of the copy would block the drop
        using (var pooled = new NpgsqlConnection(ConnectionString(baseConnectionString, database)))
        {
            NpgsqlConnection.ClearPool(pooled);
        }

        using var connection = OpenAdmin(baseConnectionString);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Execute(connection, $"DROP DATABASE IF EXISTS {database} WITH (FORCE)");
                return;
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InsufficientPrivilege && attempt < DropAttempts)
            {
                // FORCE may not end a backend the test role does not own, such as an autovacuum worker that just started on
                // the copy. Such a worker ends soon, so the drop is tried again.
                Thread.Sleep(TimeSpan.FromMilliseconds(250 * attempt));
            }
        }
    }

    /// <summary>The Schema and Seed scripts, as <see cref="DatabaseMigrator.Upgrade"/> applies them without Demo.</summary>
    public static IEnumerable<(string Folder, string Name)> MigrationScripts() =>
        DatabaseMigrator.ScriptNames("Schema").Select(n => ("Schema", n))
            .Concat(DatabaseMigrator.ScriptNames("Seed").Select(n => ("Seed", n)));

    private static string Ensure(string baseConnectionString, string name, Action<string> build)
    {
        WithLock(baseConnectionString, shared: false, connection =>
        {
            if (Exists(connection, name))
            {
                // Marks the template as in use, so the clean-up of other runs keeps it
                Execute(connection, $"COMMENT ON DATABASE {name} IS '{DateTime.UtcNow:O}'");
                return;
            }

            // A build left by a stopped run is never used: the template gets its name only once it is complete
            var buildName = name + "_build";
            Execute(connection, $"DROP DATABASE IF EXISTS {buildName} WITH (FORCE)");
            Execute(connection, $"CREATE DATABASE {buildName}");

            var buildConnection = new NpgsqlConnectionStringBuilder(ConnectionString(baseConnectionString, buildName))
            {
                Pooling = false,
            }.ToString();
            build(buildConnection);

            Execute(connection, $"ALTER DATABASE {buildName} RENAME TO {name}");
            // No connection may be open on a template while it is copied
            Execute(connection, $"ALTER DATABASE {name} WITH ALLOW_CONNECTIONS false");
            Execute(connection, $"COMMENT ON DATABASE {name} IS '{DateTime.UtcNow:O}'");
            RemoveUnused(connection);
        });
        return name;
    }

    // Templates of earlier scripts. Copies always take the shared lock, so no copy is running while this holds the exclusive one
    private static void RemoveUnused(NpgsqlConnection connection)
    {
        var unused = new List<string>();
        using (var command = new NpgsqlCommand(
            """
            SELECT d.datname, shobj_description(d.oid, 'pg_database')
            FROM pg_database d WHERE d.datname LIKE @prefix AND d.datname NOT LIKE '%\_build'
            """, connection))
        {
            command.Parameters.AddWithValue("prefix", Prefix + "%");
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var used = reader.IsDBNull(1) ? (DateTime?)null : DateTime.TryParse(reader.GetString(1), null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at : null;
                if (used is null || DateTime.UtcNow - used.Value > KeepFor)
                {
                    unused.Add(reader.GetString(0));
                }
            }
        }

        foreach (var name in unused)
        {
            Execute(connection, $"DROP DATABASE IF EXISTS \"{name.Replace("\"", "\"\"")}\" WITH (FORCE)");
        }
    }

    private static string Hash(string key, IEnumerable<(string Folder, string Name)> scripts)
    {
        var assembly = typeof(DatabaseMigrator).Assembly;
        using var buffer = new MemoryStream();
        buffer.Write(Encoding.UTF8.GetBytes($"{Version}\n{key}\n"));
        foreach (var (folder, name) in scripts)
        {
            buffer.Write(Encoding.UTF8.GetBytes($"{folder}/{name}\n"));
            using var stream = assembly.GetManifestResourceStream(DatabaseMigrator.ResourcePrefix(folder) + name)!;
            stream.CopyTo(buffer);
            buffer.WriteByte((byte)'\n');
        }
        return Convert.ToHexString(SHA256.HashData(buffer.ToArray()))[..16].ToLowerInvariant();
    }

    private static void WithLock(string baseConnectionString, bool shared, Action<NpgsqlConnection> action)
    {
        using var connection = OpenAdmin(baseConnectionString);
        var take = shared ? "pg_advisory_lock_shared" : "pg_advisory_lock";
        using (var command = new NpgsqlCommand($"SELECT {take}({Key})", connection) { CommandTimeout = WaitSeconds })
        {
            command.ExecuteNonQuery();
        }

        // Closing the unpooled connection ends the session and so frees the lock
        action(connection);
    }

    // Its own unpooled connection to the configured test database: closing it ends the session
    private static NpgsqlConnection OpenAdmin(string baseConnectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(baseConnectionString) { Pooling = false };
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
