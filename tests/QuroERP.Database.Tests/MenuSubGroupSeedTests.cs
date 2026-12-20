using FluentAssertions;

namespace QuroERP.Database.Tests;

/// <summary>
/// 0807_seed_sys_menu_sub_groups (TASK-CORE-153, app-shell.md 3.1 "기본 소제목" and "기존 회사 이관"): each company gets the
/// default sub-groups under its modules, and the screen menus still where the seed put them move under the sub-groups. A menu the
/// company moved and a sub-group the company made stay, a second run changes nothing, and no third level is made.
/// </summary>
public class MenuSubGroupSeedTests(MigratedSchemaFixture db) : IClassFixture<MigratedSchemaFixture>
{
    // app-shell.md 3.1 "기본 소제목": sub-group, module, en name, and the screen menus it holds
    private static readonly (string Code, string Module, string Name, string[] Screens)[] SubGroups =
    [
        ("G1BAS1", "G1BA", "Items", ["G1BA01", "G1BA04", "G1BA06", "G1BA08", "G1BA09", "G1BA14"]),
        ("G1BAS2", "G1BA", "Business Partners", ["G1BA10", "G1BA13", "G2MM20", "G3SD01", "G3SD13"]),
        ("G1BAS3", "G1BA", "Prices", ["G1BA05", "G1BA07"]),
        ("G1BAS4", "G1BA", "Warehouses", ["G1BA11", "G1BA12"]),
        ("G1BAS5", "G1BA", "Codes", ["G1BA02", "G1BA03"]),
        ("G2MMS1", "G2MM", "Purchasing", ["G2MM01", "G2MM16", "G2MM19", "G2MM21"]),
        ("G2MMS2", "G2MM", "Receiving & Payables", ["G2MM02", "G2MM03", "G2MM11", "G2MM13", "G2MM14", "G2MM22", "G2MM23"]),
        ("G2MMS3", "G2MM", "Inventory", ["G2MM07", "G2MM10", "G2MM12", "G2MM15"]),
        ("G2MMS4", "G2MM", "Pallets & Labels", ["G2MM04", "G2MM05", "G2MM06"]),
        ("G2MMS5", "G2MM", "PDA", ["G2MM08", "G2MM09", "G3SD06"]),
        ("G2MMS6", "G2MM", "Closing", ["G2MM17", "G2MM18"]),
        ("G3SDS1", "G3SD", "Quotes & Orders", ["G3SD02", "G3SD11", "G3SD12", "G3SD15", "G3SD16", "G3SD17", "G3SD18"]),
        ("G3SDS2", "G3SD", "Shipping", ["G3SD03", "G3SD05", "G3SD19"]),
        ("G3SDS3", "G3SD", "Billing & Receivables", ["G3SD04", "G3SD07", "G3SD08", "G3SD09", "G3SD10", "G3SD14"]),
        ("G4RPS1", "G4RP", "Sales", ["G4RP01", "G4RP12", "G4RP14", "G4RP16", "G4RP17", "G4RP29", "G4RP30"]),
        ("G4RPS2", "G4RP", "Customers & AR",
            ["G4RP02", "G4RP13", "G4RP19", "G4RP20", "G4RP23", "G4RP26", "G4RP27", "G4RP28", "G4RP31", "G4RP32"]),
        ("G4RPS3", "G4RP", "Vendors & AP", ["G4RP04", "G4RP05", "G4RP06", "G4RP07", "G4RP37"]),
        ("G4RPS4", "G4RP", "Inventory", ["G4RP03", "G4RP10", "G4RP35", "G4RP36"]),
        ("G4RPS5", "G4RP", "Tax", ["G4RP11", "G4RP33", "G4RP34"]),
        ("G5ADS1", "G5AD", "Company & Localization", ["G5AD01", "G5AD02", "G5AD06", "G5AD09"]),
        ("G5ADS2", "G5AD", "Tax", ["G5AD07", "G5AD08"]),
        ("G5ADS3", "G5AD", "Users & Access", ["G5AD03", "G5AD04", "G5AD05"]),
    ];

    private static string SubGroupCodes => string.Join(", ", SubGroups.Select(s => $"'{s.Code}'"));

    // Every menu of the company with its parent, for comparing before and after
    private const string MenuRows = """
        SELECT m.menu_code, m.type, coalesce(m.program_id, ''), m.module, m.valid_flag, coalesce(p.menu_code, '')
        FROM sys_menu m LEFT JOIN sys_menu p ON p.id = m.parent_menu_id WHERE m.company_id = @id ORDER BY 1
        """;

    private const string RoleMenuRows = """
        SELECT r.role_code, m.menu_code, x.full_access FROM sys_role_menu x JOIN sys_role r ON r.id = x.role_id
        JOIN sys_menu m ON m.id = x.menu_id WHERE x.company_id = @id ORDER BY 1, 2
        """;

    [DatabaseFact, Trait("Id", "CORE-153-IT-01")]
    public async Task TwoCompanies_GetTheDefaultSubGroups_SeededScreensMove_CompanyChangesStay_AndASecondRunChangesNothing()
    {
        await Companies.SetUpAsync(db);
        // Both companies as they were before the script: screen menus under the module of their code prefix, no sub-groups
        foreach (var company in new[] { Companies.Us, Companies.Kr })
        {
            Companies.Execute(db, $"""
                UPDATE sys_menu c SET parent_menu_id = g.id
                FROM sys_menu s, sys_menu g
                WHERE s.id = c.parent_menu_id AND s.menu_code IN ({SubGroupCodes})
                  AND c.company_id = @id AND g.company_id = @id AND g.menu_code = left(c.menu_code, 4);
                DELETE FROM sys_menu WHERE company_id = @id AND menu_code IN ({SubGroupCodes});
                """, company);
        }
        // The KR company moved G3SD01 under G5AD and made its own sub-group G1BAS9
        Companies.Execute(db, """
            UPDATE sys_menu SET parent_menu_id = (SELECT id FROM sys_menu WHERE company_id = @id AND menu_code = 'G5AD')
            WHERE company_id = @id AND menu_code = 'G3SD01';
            INSERT INTO sys_menu (company_id, menu_code, name, type, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT @id, 'G1BAS9', 'Own Group', 'M', 'bc', id, 'Y', 'admin', 'admin' FROM sys_menu WHERE company_id = @id AND menu_code = 'G1BA';
            """, Companies.Kr);
        Companies.Rows(db, $"SELECT count(*) FROM sys_menu WHERE menu_code IN ({SubGroupCodes})", Companies.Us).Should().Equal("0");
        var usBefore = Companies.Rows(db, MenuRows, Companies.Us);
        var krBefore = Companies.Rows(db, MenuRows, Companies.Kr);
        var usRoleMenus = Companies.Rows(db, RoleMenuRows, Companies.Us);
        var krRoleMenus = Companies.Rows(db, RoleMenuRows, Companies.Kr);

        SeedScript.Run(db, SeedScript.SubGroups);

        // US: the 22 sub-groups of the table under its modules, and every seeded screen menu under its sub-group
        Companies.Rows(db, $"""
            SELECT m.menu_code, m.type, m.module, m.name, m.valid_flag, coalesce(m.program_id, '-'), p.menu_code, p.module
            FROM sys_menu m JOIN sys_menu p ON p.id = m.parent_menu_id
            WHERE m.company_id = @id AND m.menu_code IN ({SubGroupCodes}) ORDER BY 1
            """, Companies.Us).Should().Equal(SubGroups.Select(s => $"{s.Code}|M|{ModuleOf(usBefore, s.Module)}|{s.Name}|Y|-|{s.Module}|{ModuleOf(usBefore, s.Module)}"));
        var usAfter = Companies.Rows(db, MenuRows, Companies.Us);
        var expectedUs = usBefore.Select(row => Moved(row, keep: [])).ToList();
        usAfter.Except(SubGroupRows(usAfter)).Should().Equal(expectedUs, "the seeded screen menus move, nothing else changes");
        usAfter.Where(r => r.Split('|')[1] == "P" && r.Split('|')[5].Length == 4).Should().BeEmpty("no seeded screen is left under a module");

        // KR: the same, except the menu it moved and the sub-group it made
        var krAfter = Companies.Rows(db, MenuRows, Companies.Kr);
        krAfter.Except(SubGroupRows(krAfter)).Should().Equal(krBefore.Select(row => Moved(row, keep: ["G3SD01"])));
        krAfter.Should().Contain(["G3SD01|P|/sd/customer|sd|Y|G5AD", "G1BAS9|M||bc|Y|G1BA"]);
        SubGroupRows(krAfter).Should().HaveCount(SubGroups.Length);

        // Menu codes, modules, valid flags and role menus are not changed; nothing points across companies; two levels only
        Companies.Rows(db, RoleMenuRows, Companies.Us).Should().Equal(usRoleMenus);
        Companies.Rows(db, RoleMenuRows, Companies.Kr).Should().Equal(krRoleMenus);
        Companies.Rows(db, """
            SELECT count(*) FROM sys_menu c JOIN sys_menu p ON p.id = c.parent_menu_id WHERE c.company_id <> p.company_id
            UNION ALL
            SELECT count(*) FROM sys_menu c JOIN sys_menu p ON p.id = c.parent_menu_id JOIN sys_menu g ON g.id = p.parent_menu_id
            WHERE g.parent_menu_id IS NOT NULL OR (c.type = 'M' AND p.parent_menu_id IS NOT NULL)
            """, Companies.Us).Should().Equal("0", "0");

        // A second run changes nothing in either company
        SeedScript.Run(db, SeedScript.SubGroups);
        Companies.Rows(db, MenuRows, Companies.Us).Should().Equal(usAfter);
        Companies.Rows(db, MenuRows, Companies.Kr).Should().Equal(krAfter);
    }

    // The sub-group rows of the table in a MenuRows result
    private static List<string> SubGroupRows(List<string> rows) =>
        rows.Where(r => SubGroups.Any(s => r.StartsWith(s.Code + "|", StringComparison.Ordinal))).ToList();

    // The module value of a module menu in a MenuRows result
    private static string ModuleOf(List<string> rows, string moduleCode) =>
        rows.Single(r => r.StartsWith(moduleCode + "|", StringComparison.Ordinal)).Split('|')[3];

    // A MenuRows row as the script leaves it: a screen of the table still under the module of its code prefix gets its sub-group
    private static string Moved(string row, string[] keep)
    {
        var cells = row.Split('|');
        var group = SubGroups.FirstOrDefault(s => s.Screens.Contains(cells[0]));
        if (group.Code is null || keep.Contains(cells[0]) || cells[1] != "P" || cells[5] != cells[0][..4])
        {
            return row;
        }
        cells[5] = group.Code;
        return string.Join('|', cells);
    }
}
