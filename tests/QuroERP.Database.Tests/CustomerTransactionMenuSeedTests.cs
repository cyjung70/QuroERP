using FluentAssertions;

namespace QuroERP.Database.Tests;

/// <summary>
/// Seed 0776 (TASK-SD-049): the customer transaction report menu G4RP26 under each company's own Reports group, with Full Access
/// for that company's admin role (app-shell.md 3.2, BC-BR-214), on a database without the company_id default (TASK-CORE-104).
/// </summary>
public class CustomerTransactionMenuSeedTests(MigratedSchemaFixture db) : IClassFixture<MigratedSchemaFixture>
{
    private const string Script = "0776_seed_sys_menu_customer_transactions.sql";

    // The company's menu for the path, its group's company and the company of the admin role that has Full Access to it
    private const string Menu = """
        SELECT concat_ws(' ', m.menu_code, g.menu_code, g.company_id = m.company_id, r.role_code, r.company_id = m.company_id, rm.full_access)
        FROM sys_menu m
        JOIN sys_menu g ON g.id = m.parent_menu_id
        LEFT JOIN sys_role_menu rm ON rm.menu_id = m.id
        LEFT JOIN sys_role r ON r.id = rm.role_id
        WHERE m.company_id = @id AND m.program_id = '/sd/report-customer-transactions'
        """;

    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public async Task EveryCompany_GetsTheMenuUnderItsOwnGroup_ForItsAdmin_AndASecondRunChangesNothing()
    {
        await Companies.SetUpAsync(db);
        Companies.Execute(db, """
            DELETE FROM sys_role_menu WHERE company_id = @id
              AND menu_id IN (SELECT id FROM sys_menu WHERE company_id = @id AND program_id = '/sd/report-customer-transactions');
            DELETE FROM sys_menu WHERE company_id = @id AND program_id = '/sd/report-customer-transactions';
            """, Companies.Kr);
        Companies.Rows(db, Menu, Companies.Kr).Should().BeEmpty();

        SeedScript.Run(db, Script);
        // The sub-group script (0807) runs after it on a real database and moves the menu under the sub-group
        SeedScript.Run(db, SeedScript.SubGroups);
        var counts = SeedScript.Counts(db);
        SeedScript.Run(db, Script);
        SeedScript.Run(db, SeedScript.SubGroups);

        foreach (var company in new[] { Companies.Us, Companies.Kr })
        {
            Companies.Rows(db, Menu, company).Should().Equal(["G4RP26 G4RPS2 t admin t Y"], company);
        }
        SeedScript.Counts(db).Should().Equal(counts);
    }
}
