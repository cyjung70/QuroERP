using FluentAssertions;
using Npgsql;
using QuroErp.Tests.Common;

namespace QuroERP.Database.Tests;

/// <summary>Runs one Seed script again on a fixture schema, in one transaction as DbUp does (TASK-CORE-104).</summary>
internal static class SeedScript
{
    public const string AllCompanies = "0744_seed_company_menu_code_all_companies.sql";
    public const string SubGroups = "0807_seed_sys_menu_sub_groups.sql";

    public static void Run(MigratedSchemaFixture db, string name)
    {
        using var stream = typeof(DatabaseMigrator).Assembly.GetManifestResourceStream(DatabaseMigrator.ResourcePrefix("Seed") + name)!;
        using var reader = new StreamReader(stream);
        var sql = reader.ReadToEnd();
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    /// <summary>Rows of the tables the script writes, for the whole schema.</summary>
    public static List<string> Counts(MigratedSchemaFixture db) => Companies.Rows(db, """
        SELECT 'menu', count(*) FROM sys_menu
        UNION ALL SELECT 'role_menu', count(*) FROM sys_role_menu
        UNION ALL SELECT 'minor', count(*) FROM sys_code_minor
        UNION ALL SELECT 'minor_tr', count(*) FROM sys_code_minor_translation
        """, Companies.Us);
}

/// <summary>
/// The Seed menus, role menus and codes written without a company reach every company (TASK-CORE-104, codes.md): a company
/// that lacks them gets them, rows mixed between companies are put back in one company, and a second run changes nothing.
/// </summary>
public class CompanySeedAllCompaniesTests(MigratedSchemaFixture db) : IClassFixture<MigratedSchemaFixture>
{
    private static readonly string[] ScreenPaths =
    [
        "/mm/location", "/mm/pallet", "/mm/label-format", "/mm/label-print", "/sd/assembly", "/mm/lot-trace", "/mm/pda-receipt",
        "/mm/pda-move", "/sd/pda-issue", "/mm/stock-transfer", "/mm/ap-payment", "/mm/report-inventory-statement", "/sd/ar-receipt",
        "/sd/credit-memo", "/sd/credit-memo-apply", "/sd/credit-memo-apply-receipt", "/sd/report-open-sales-order",
        "/sd/report-ar-aging",
    ];

    [DatabaseFact, Trait("Id", "CORE-104-IT-01")]
    public async Task ACompanyWithoutTheSeedRows_GetsThem_MixedRowsAreRepaired_AndASecondRunChangesNothing()
    {
        await Companies.SetUpAsync(db);
        var paths = string.Join(", ", ScreenPaths.Select(p => $"'{p}'"));
        // The KR company as the Seed scripts without a company left it: none of their screen menus and payment codes, a code of
        // its Major in the US company, a role menu from its admin role to a US menu, and a menu under the US group
        Companies.Execute(db, $"""
            DELETE FROM sys_role_menu WHERE company_id = @id AND menu_id IN (SELECT id FROM sys_menu WHERE company_id = @id AND program_id IN ({paths}));
            DELETE FROM sys_menu WHERE company_id = @id AND program_id IN ({paths});
            DELETE FROM sys_code_minor_translation WHERE minor_id IN (
                SELECT n.id FROM sys_code_minor n JOIN sys_code_major m ON m.id = n.major_id
                WHERE n.company_id = @id AND m.major_code IN ('AP_PAYMENT_METHOD', 'AR_PAYMENT_METHOD'));
            DELETE FROM sys_code_minor WHERE company_id = @id AND major_id IN (
                SELECT id FROM sys_code_major WHERE major_code IN ('AP_PAYMENT_METHOD', 'AR_PAYMENT_METHOD'));
            INSERT INTO sys_code_minor (company_id, major_id, minor_code, sort_order, created_by, updated_by)
            SELECT u.id, m.id, 'CASH', 10, 'system', 'system' FROM sys_code_major m, bc_company u
            WHERE m.company_id = @id AND m.major_code = 'AP_PAYMENT_METHOD' AND u.company_code = 'MAIN';
            INSERT INTO sys_role_menu (company_id, role_id, menu_id, full_access, created_by, updated_by)
            SELECT u.company_id, r.id, u.id, 'Y', 'system', 'system' FROM sys_role r, sys_menu u
            WHERE r.company_id = @id AND r.role_code = 'admin' AND u.company_id <> @id AND u.program_id = '/mm/location';
            UPDATE sys_menu c SET parent_menu_id = (SELECT g.id FROM sys_menu g WHERE g.company_id <> @id AND g.menu_code = 'G2MM')
            WHERE c.company_id = @id AND c.menu_code = 'G2MM01';
            """, Companies.Kr);
        Companies.Rows(db, "SELECT count(*) FROM sys_menu WHERE company_id = @id AND program_id = '/mm/ap-payment'", Companies.Kr)
            .Should().Equal("0");

        SeedScript.Run(db, SeedScript.AllCompanies);
        // The later sub-group script (0807) moves the screen menus 0744 put under the KR modules, as it does on a real database
        SeedScript.Run(db, SeedScript.SubGroups);

        foreach (var query in Companies.SeedQueries)
        {
            var us = Companies.Rows(db, query, Companies.Us);
            us.Should().NotBeEmpty(query);
            Companies.Rows(db, query, Companies.Kr).Should().Equal(us, query);
        }
        foreach (var code in new[] { Companies.Us, Companies.Kr })
        {
            Companies.Rows(db, $"""
                SELECT count(*) FROM sys_menu m JOIN sys_role_menu x ON x.menu_id = m.id JOIN sys_role r ON r.id = x.role_id
                WHERE m.company_id = @id AND r.role_code = 'admin' AND x.full_access = 'Y' AND m.program_id IN ({paths})
                """, code).Should().Equal(new[] { ScreenPaths.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) }, "the admin role of {0} has every screen of the scripts", code);
        }
        // Nothing points across companies
        Companies.Rows(db, """
            SELECT count(*) FROM sys_code_minor n JOIN sys_code_major m ON m.id = n.major_id WHERE n.company_id <> m.company_id
            UNION ALL
            SELECT count(*) FROM sys_role_menu x JOIN sys_role r ON r.id = x.role_id JOIN sys_menu m ON m.id = x.menu_id
            WHERE x.company_id <> r.company_id OR x.company_id <> m.company_id
            UNION ALL
            SELECT count(*) FROM sys_menu c JOIN sys_menu p ON p.id = c.parent_menu_id WHERE c.company_id <> p.company_id
            """, Companies.Kr).Should().Equal("0", "0", "0");

        var counts = SeedScript.Counts(db);
        SeedScript.Run(db, SeedScript.AllCompanies);
        SeedScript.Run(db, SeedScript.SubGroups);
        SeedScript.Counts(db).Should().Equal(counts, "a second run adds or removes nothing");
    }
}

/// <summary>
/// The transition default is gone (TASK-CORE-104, database.md "회사 키"): no company_id has a default, the function is dropped,
/// and on an installed database (a company set up) an INSERT without a company fails.
/// </summary>
public class CompanyKeyWithoutDefaultTests(MigratedSchemaFixture db) : IClassFixture<MigratedSchemaFixture>
{
    private const string CompanyColumns = """
        SELECT c.table_name || ' ' || c.is_nullable || ' ' || coalesce(c.column_default, '-') FROM information_schema.columns c
        JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name AND t.table_type = 'BASE TABLE'
        WHERE c.table_schema = current_schema() AND c.column_name = 'company_id' ORDER BY 1
        """;

    [DatabaseFact, Trait("Id", "CORE-104-IT-02")]
    public async Task AfterInstallation_CompanyIdHasNoDefault_IsNotNull_AndAnInsertWithoutACompanyFails()
    {
        db.FirstRun!.Successful.Should().BeTrue(db.FirstRun.Error?.Message);
        using (var connection = db.Open())
        using (var function = new NpgsqlCommand("SELECT to_regproc('sys_default_company_id') IS NULL", connection))
        {
            function.ExecuteScalar().Should().Be(true, "the transition default function is dropped");
        }

        // Installation: Schema → Seed (by the fixture) → --set-country → --create-admin (database.md "실행")
        await Companies.SetUpAsync(db);
        (await AdminAccount.CreateOrResetAsync(db.ConnectionString, "admin", "Init-Pass-1", Companies.Us, CancellationToken.None)).Should().BeTrue();

        var columns = SchemaLock.Run(db.ConnectionString, () => Companies.Rows(db, CompanyColumns, Companies.Us));
        columns.Should().HaveCountGreaterThan(50).And.OnlyContain(c => c.EndsWith(" NO -", StringComparison.Ordinal),
            "company_id is NOT NULL without a default");
        Companies.Rows(db, "SELECT count(*) FROM sys_menu WHERE company_id IS NULL", Companies.Us).Should().Equal("0");

        var withoutCompany = () => Companies.Execute(db,
            "INSERT INTO bc_item (item_cd, created_by, updated_by) VALUES ('NO-COMPANY', 't', 't')", Companies.Us);
        withoutCompany.Should().Throw<PostgresException>().Which.SqlState.Should().Be(PostgresErrorCodes.NotNullViolation);
        Companies.Execute(db,
            "INSERT INTO bc_item (company_id, item_cd, created_by, updated_by) VALUES (@id, 'WITH-COMPANY', 't', 't')", Companies.Us);

        // A migration afterwards keeps it so and runs nothing again
        var again = SchemaLock.Upgrade(db.ConnectionString, includeDemo: false, db.Schema, new DbUp.Engine.Output.NoOpUpgradeLog());
        again.Successful.Should().BeTrue(again.Error?.Message);
        again.Scripts.Should().BeEmpty();
        SchemaLock.Run(db.ConnectionString, () => Companies.Rows(db, CompanyColumns, Companies.Us)).Should().Equal(columns);
    }
}
