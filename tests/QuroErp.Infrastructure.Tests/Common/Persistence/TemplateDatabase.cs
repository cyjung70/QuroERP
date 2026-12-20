using DbUp.Engine.Output;
using QuroERP.Database;
using QuroErp.Tests.Common;

namespace QuroErp.Infrastructure.Tests.Common.Persistence;

/// <summary>
/// Copies of one migrated database (Schema and Seed scripts), so a test collection does not run every script again
/// (<see cref="TestTemplates"/>). Test-only.
/// </summary>
public static class TemplateDatabase
{
    /// <summary>The schema the scripts were applied to in every copy.</summary>
    public const string Schema = TestTemplates.Schema;

    /// <summary>Makes a new database t_&lt;guid&gt; from the migrated template and returns its name.</summary>
    public static string Clone() =>
        TestTemplates.Clone(TestDatabase.ConnectionString!, "migrated", TestTemplates.MigrationScripts(), connectionString =>
        {
            var result = DatabaseMigrator.Upgrade(connectionString, includeDemo: false, Schema, new NoOpUpgradeLog());
            if (!result.Successful)
            {
                throw new InvalidOperationException($"Template migration failed: {result.ErrorScript?.Name}", result.Error);
            }
        });

    /// <summary>The connection string of a copy made by <see cref="Clone"/>.</summary>
    public static string ConnectionString(string database) => TestTemplates.ConnectionString(TestDatabase.ConnectionString!, database);

    /// <summary>Drops a copy made by <see cref="Clone"/>.</summary>
    public static void Drop(string database) => TestTemplates.Drop(TestDatabase.ConnectionString!, database);
}
