using FluentAssertions;

namespace QuroERP.Database.Tests;

/// <summary>
/// The stock reconciliation menu seed names its company (TASK-MM-029, database.md "회사 키"): after 0745 dropped the
/// company_id default, each company gets the menu under its own group with its own admin Full Access, once.
/// </summary>
public class StockReconciliationMenuSeedTests(MigratedSchemaFixture db) : IClassFixture<MigratedSchemaFixture>
{
    private const string Script = "0789_seed_sys_menu_stock_reconciliation.sql";

    private const string MenuOfCompany = """
        SELECT concat_ws(' ', m.menu_code, m.program_id, rm.full_access, g.company_id = m.company_id, rm.company_id = m.company_id)
        FROM sys_menu m
        JOIN sys_menu g ON g.id = m.parent_menu_id
        LEFT JOIN sys_role_menu rm ON rm.menu_id = m.id
        WHERE m.company_id = @id AND m.program_id = '/mm/stock-reconciliation'
        """;

    [DatabaseFact, Trait("Id", "MM-029-IT-02"), Trait("Rule", "BC-BR-214")]
    public async Task TwoCompaniesWithoutTheMenu_EachGetsItUnderItsOwnGroup_Once()
    {
        await Companies.SetUpAsync(db);
        foreach (var company in new[] { Companies.Us, Companies.Kr })
        {
            Companies.Execute(db, """
                DELETE FROM sys_role_menu WHERE menu_id IN (
                    SELECT id FROM sys_menu WHERE company_id = @id AND program_id = '/mm/stock-reconciliation');
                DELETE FROM sys_menu WHERE company_id = @id AND program_id = '/mm/stock-reconciliation';
                """, company);
        }

        SeedScript.Run(db, Script);
        SeedScript.Run(db, Script);

        foreach (var company in new[] { Companies.Us, Companies.Kr })
        {
            Companies.Rows(db, MenuOfCompany, company).Should().Equal("G2MM15 /mm/stock-reconciliation Y t t");
        }
        Companies.Rows(db, "SELECT count(*) FROM sys_menu WHERE company_id IS NULL", Companies.Us).Should().Equal("0");
    }
}
