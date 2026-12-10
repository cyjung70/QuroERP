using FluentAssertions;

namespace QuroERP.Database.Tests;

public partial class MigrationTests
{
    // 0766 (TASK-SD-028): the report gets G4RP17 under the reports group with Full Access for the admin role, once; a database
    // whose G4RP17 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_MonthlyAverageSalesMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
    {
        const string Groups = """
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G4RP', 'Reports', 'M', 'rpt', 'Y', 't', 't');
            """;
        const string Menus = """
            SELECT concat_ws(' ', m.menu_code, m.program_id, rm.full_access)
            FROM sys_menu m LEFT JOIN sys_role_menu rm ON rm.menu_id = m.id
            WHERE m.parent_menu_id IS NOT NULL
            ORDER BY m.menu_code
            """;
        using var fresh = new ScratchSchema();
        fresh.ApplySchemaScriptsBefore("9999");
        fresh.Execute(Groups);
        using var taken = new ScratchSchema();
        taken.ApplySchemaScriptsBefore("9999");
        taken.Execute(Groups + """
            INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT 'G4RP17', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0766_seed_sys_menu_monthly_average_sales_report.sql");
            schema.ApplyScript("Seed", "0766_seed_sys_menu_monthly_average_sales_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP17 /sd/report-monthly-average-sales Y");
        taken.Rows(Menus).Should().Equal("G4RP17 /sd/report-other");
    }
}
