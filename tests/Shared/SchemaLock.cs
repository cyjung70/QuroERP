using DbUp.Engine;
using DbUp.Engine.Output;
using Npgsql;
using QuroERP.Database;

namespace QuroErp.Tests.Common;

/// <summary>
/// One database-wide lock for the test steps that drop functions or read column defaults of every schema: migrations, schema
/// drops and information_schema.columns.column_default queries. Test projects run in parallel on one database, and
/// information_schema.columns decodes the defaults of other test schemas too; a function dropped meanwhile by another schema's
/// migration (Seed 0745) or schema drop made that read fail with "cache lookup failed for function". Test-only; nested calls in
/// one flow do not wait for themselves.
/// </summary>
public static class SchemaLock
{
    /// <summary>The advisory lock key, "QUROTEST" in ASCII.</summary>
    public const long Key = 0x5155524F54455354;

    private const int WaitSeconds = 600;

    private static readonly AsyncLocal<bool> Held = new();

    /// <summary>True while this flow holds the lock.</summary>
    public static bool IsHeld => Held.Value;

    public static void Run(string connectionString, Action action) =>
        Run(connectionString, () =>
        {
            action();
            return true;
        });

    public static T Run<T>(string connectionString, Func<T> action)
    {
        if (Held.Value)
        {
            return action();
        }

        // Its own unpooled connection: closing it always ends the session and so frees the lock
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false };
        using var connection = new NpgsqlConnection(builder.ToString());
        connection.Open();
        using (var take = new NpgsqlCommand($"SELECT pg_advisory_lock({Key})", connection) { CommandTimeout = WaitSeconds })
        {
            try
            {
                take.ExecuteNonQuery();
            }
            catch (NpgsqlException e)
            {
                throw new TimeoutException($"The test schema lock was not free within {WaitSeconds} s.", e);
            }
        }

        Held.Value = true;
        try
        {
            return action();
        }
        finally
        {
            Held.Value = false;
            try
            {
                using var release = new NpgsqlCommand($"SELECT pg_advisory_unlock({Key})", connection);
                release.ExecuteNonQuery();
            }
            catch (NpgsqlException)
            {
                // A broken session has ended, and with it the lock
            }
        }
    }

    /// <summary>The migration of a test schema, under the lock.</summary>
    public static DatabaseUpgradeResult Upgrade(string connectionString, bool includeDemo, string schema, IUpgradeLog log) =>
        Run(connectionString, () => DatabaseMigrator.Upgrade(connectionString, includeDemo, schema, log));

    /// <summary>Drops a test schema under the lock. The name is the caller's own t_&lt;guid&gt;, never input.</summary>
    public static void DropSchema(string connectionString, string schema) =>
        Run(connectionString, () =>
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = null };
            using var connection = new NpgsqlConnection(builder.ToString());
            connection.Open();
            using var command = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", connection);
            command.ExecuteNonQuery();
        });
}
