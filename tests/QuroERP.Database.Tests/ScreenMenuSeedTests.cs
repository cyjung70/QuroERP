using FluentAssertions;
using QuroErp.Domain.Common.Auth;

namespace QuroERP.Database.Tests;

/// <summary>
/// 0701_seed_sys_menu_screens (TASK-CORE-059): on a new database with only Schema and Seed applied, the admin role has Full Access
/// through a menu in use to every screen path that guards an API, so admin gets no 403 on any change (app-shell.md 3.2).
/// The API tests check that every change has a policy on one of these paths.
/// </summary>
public partial class MigrationTests
{
    [DatabaseFact, Trait("Id", "CORE-059-IT-01"), Trait("Rule", "BC-BR-214")]
    public void Seed_AdminHasFullAccess_ToEveryScreenPathThatGuardsAnApi()
    {
        var granted = Query<string>("""
            SELECT DISTINCT m.program_id
            FROM sys_role r
            JOIN sys_role_menu rm ON rm.role_id = r.id
            JOIN sys_menu m ON m.id = rm.menu_id
            WHERE r.role_code = 'admin' AND r.use_yn AND m.valid_flag = 'Y' AND rm.full_access = 'Y' AND m.program_id IS NOT NULL
            """);

        granted.Should().Contain(ScreenPaths.All);
    }

    // 0807 (TASK-CORE-153): every seeded screen menu sits under a default sub-group (an M menu directly under a module), two levels
    [DatabaseFact, Trait("Id", "CORE-059-IT-02")]
    public void Seed_ScreenMenus_SitUnderTheirGroups_AndOtherRolesGetNoAssignment()
    {
        var misplaced = Query<string>("""
            SELECT m.menu_code FROM sys_menu m
            LEFT JOIN sys_menu g ON g.id = m.parent_menu_id
            LEFT JOIN sys_menu r ON r.id = g.parent_menu_id
            WHERE m.type = 'P'
              AND NOT (g.type = 'M' AND g.menu_code LIKE r.menu_code || 'S%' AND r.type = 'M' AND r.parent_menu_id IS NULL)
            """);
        var others = Query<long>("""
            SELECT count(*) FROM sys_role_menu rm JOIN sys_role r ON r.id = rm.role_id WHERE r.role_code <> 'admin'
            """);

        misplaced.Should().BeEmpty();
        others.Single().Should().Be(0);
    }

    // 0728 (TASK-CORE-071): the PDA screens have menus of their own, granted like the PC screens (screens.md "PDA 화면")
    [DatabaseFact, Trait("Id", "CORE-071-IT-01"), Trait("Rule", "BC-BR-214")]
    public void Seed_PdaMenus_HaveTheirOwnPaths_WithAdminFullAccess()
    {
        var menus = Query<string>("""
            SELECT m.menu_code || ' ' || m.program_id
            FROM sys_menu m
            JOIN sys_role_menu rm ON rm.menu_id = m.id AND rm.full_access = 'Y'
            JOIN sys_role r ON r.id = rm.role_id AND r.role_code = 'admin'
            WHERE m.program_id LIKE '%/pda-%' AND m.valid_flag = 'Y'
            ORDER BY m.menu_code
            """);

        menus.Should().Equal("G2MM08 /mm/pda-receipt", "G2MM09 /mm/pda-move", "G3SD06 /sd/pda-issue");
    }

    // 0735 (TASK-MM-022): a database where G4RP01 already opens another report keeps it, and the inventory statement gets its own
    // menu G4RP03, found by its path, once
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_InventoryStatementMenu_TakesNoOtherScreensCode_AndIsAddedOnce()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore("9999");
        schema.Execute("""
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G4RP', 'Reports', 'M', 'rpt', 'Y', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT 'G4RP01', 'Open Sales Orders', 'P', '/sd/report-open-sales-order', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        schema.ApplyScript("Seed", "0735_seed_sys_menu_inventory_statement.sql");
        schema.ApplyScript("Seed", "0735_seed_sys_menu_inventory_statement.sql");

        schema.Rows("""
            SELECT concat_ws(' ', m.menu_code, m.program_id, rm.full_access)
            FROM sys_menu m LEFT JOIN sys_role_menu rm ON rm.menu_id = m.id
            WHERE m.parent_menu_id IS NOT NULL
            ORDER BY m.menu_code
            """).Should().Equal("G4RP01 /sd/report-open-sales-order", "G4RP03 /mm/report-inventory-statement Y");
    }

    // 0742 (TASK-SD-011): a database where an earlier build seeded the report on G4RP01 keeps that menu and gives the admin role
    // Full Access once; another database gets G4RP01 next to the inventory statement's G4RP03
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_OpenSalesOrderMenu_KeepsAnEarlierMenu_OrIsAddedOnce()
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
        using var earlier = new ScratchSchema();
        earlier.ApplySchemaScriptsBefore("9999");
        earlier.Execute(Groups + """
            INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT 'G4RP01', 'Open Sales Orders', 'P', '/sd/report-open-sales-order', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);
        using var fresh = new ScratchSchema();
        fresh.ApplySchemaScriptsBefore("9999");
        fresh.Execute(Groups);

        foreach (var schema in new[] { earlier, fresh })
        {
            schema.ApplyScript("Seed", "0735_seed_sys_menu_inventory_statement.sql");
            schema.ApplyScript("Seed", "0742_seed_sys_menu_open_sales_order_report.sql");
            schema.ApplyScript("Seed", "0742_seed_sys_menu_open_sales_order_report.sql");
        }

        earlier.Rows(Menus).Should().Equal("G4RP01 /sd/report-open-sales-order Y", "G4RP03 /mm/report-inventory-statement Y");
        fresh.Rows(Menus).Should().Equal("G4RP01 /sd/report-open-sales-order Y", "G4RP03 /mm/report-inventory-statement Y");
    }

    // 0748 (TASK-MM-038): the vendor center gets G4RP07 under Reports with Full Access for admin once; a database where the path
    // already has a menu keeps it
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_VendorCenterMenu_IsAddedOnce_OrKeepsAnEarlierMenu()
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
        using var earlier = new ScratchSchema();
        earlier.ApplySchemaScriptsBefore("9999");
        earlier.Execute(Groups + """
            INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT 'G4RP09', 'Vendor Center', 'P', '/mm/report-vendor-center', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);
        using var fresh = new ScratchSchema();
        fresh.ApplySchemaScriptsBefore("9999");
        fresh.Execute(Groups);

        foreach (var schema in new[] { earlier, fresh })
        {
            schema.ApplyScript("Seed", "0748_seed_sys_menu_vendor_center_report.sql");
            schema.ApplyScript("Seed", "0748_seed_sys_menu_vendor_center_report.sql");
        }

        earlier.Rows(Menus).Should().Equal("G4RP09 /mm/report-vendor-center Y");
        fresh.Rows(Menus).Should().Equal("G4RP07 /mm/report-vendor-center Y");
    }

    // 0743 (TASK-SD-041): a database where an earlier build seeded the report on G4RP02 keeps that menu and gives the admin role
    // Full Access once; another database gets G4RP02 next to the open sales order report's G4RP01
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_ArAgingMenu_KeepsAnEarlierMenu_OrIsAddedOnce()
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
        using var earlier = new ScratchSchema();
        earlier.ApplySchemaScriptsBefore("9999");
        earlier.Execute(Groups + """
            INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT 'G4RP02', 'AR Aging', 'P', '/sd/report-ar-aging', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);
        using var fresh = new ScratchSchema();
        fresh.ApplySchemaScriptsBefore("9999");
        fresh.Execute(Groups);

        foreach (var schema in new[] { earlier, fresh })
        {
            schema.ApplyScript("Seed", "0742_seed_sys_menu_open_sales_order_report.sql");
            schema.ApplyScript("Seed", "0743_seed_sys_menu_ar_aging_report.sql");
            schema.ApplyScript("Seed", "0743_seed_sys_menu_ar_aging_report.sql");
        }

        earlier.Rows(Menus).Should().Equal("G4RP01 /sd/report-open-sales-order Y", "G4RP02 /sd/report-ar-aging Y");
        fresh.Rows(Menus).Should().Equal("G4RP01 /sd/report-open-sales-order Y", "G4RP02 /sd/report-ar-aging Y");
    }

    // 0753 (TASK-MM-035): a database where an early build put the unplanned receipt on G2MM12 and the stock count got no menu
    // moves the unplanned receipt to G2MM13 and gets the stock count on G2MM12 with Full Access for the admin role; a database
    // with the right codes keeps them; running it again changes nothing
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_UnplannedReceiptOnStockCountCode_IsMovedAndStockCountMenuAdded()
    {
        const string Groups = """
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G2MM', 'Inventory', 'M', 'mm', 'Y', 't', 't');
            """;
        const string Menus = """
            SELECT concat_ws(' ', m.menu_code, m.program_id, rm.full_access)
            FROM sys_menu m LEFT JOIN sys_role_menu rm ON rm.menu_id = m.id
            WHERE m.parent_menu_id IS NOT NULL
            ORDER BY m.menu_code
            """;
        const string Menu = """
            INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT @code, 'Screen', 'P', @path, 'mm', id, 'Y', 't', 't' FROM sys_menu WHERE menu_code = 'G2MM';
            """;
        using var early = new ScratchSchema();
        early.ApplySchemaScriptsBefore("9999");
        early.Execute(Groups + Menu.Replace("@code", "'G2MM12'").Replace("@path", "'/mm/unplanned-receipt'"));
        using var right = new ScratchSchema();
        right.ApplySchemaScriptsBefore("9999");
        right.Execute(Groups
            + Menu.Replace("@code", "'G2MM12'").Replace("@path", "'/mm/stock-count'")
            + Menu.Replace("@code", "'G2MM13'").Replace("@path", "'/mm/unplanned-receipt'"));

        foreach (var schema in new[] { early, right })
        {
            schema.ApplyScript("Seed", "0753_repair_unplanned_receipt_stock_count_menu_codes.sql");
            schema.ApplyScript("Seed", "0753_repair_unplanned_receipt_stock_count_menu_codes.sql");
        }

        early.Rows(Menus).Should().Equal("G2MM12 /mm/stock-count Y", "G2MM13 /mm/unplanned-receipt");
        right.Rows(Menus).Should().Equal("G2MM12 /mm/stock-count Y", "G2MM13 /mm/unplanned-receipt");
    }

    // 0747 (TASK-MM-033): the AP status report goes on G4RP06 under the reports group with Full Access for the admin role, once;
    // a database that already has the path under another code keeps it
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_ApStatusMenu_IsAddedOnce_OrKeepsAnEarlierMenu()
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
        using var earlier = new ScratchSchema();
        earlier.ApplySchemaScriptsBefore("9999");
        earlier.Execute(Groups + """
            INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT 'G4RP09', 'AP Status', 'P', '/mm/report-ap-status', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);
        using var fresh = new ScratchSchema();
        fresh.ApplySchemaScriptsBefore("9999");
        fresh.Execute(Groups);

        foreach (var schema in new[] { earlier, fresh })
        {
            schema.ApplyScript("Seed", "0747_seed_sys_menu_ap_status_report.sql");
            schema.ApplyScript("Seed", "0747_seed_sys_menu_ap_status_report.sql");
        }

        earlier.Rows(Menus).Should().Equal("G4RP09 /mm/report-ap-status Y");
        fresh.Rows(Menus).Should().Equal("G4RP06 /mm/report-ap-status Y");
    }

    // 0778 (TASK-SD-043): the AR status report goes on G4RP27 under the reports group with Full Access for the admin role, once;
    // a database that already has the path under another code keeps it
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_ArStatusMenu_IsAddedOnce_OrKeepsAnEarlierMenu()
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
        using var earlier = new ScratchSchema();
        earlier.ApplySchemaScriptsBefore("9999");
        earlier.Execute(Groups + """
            INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT 'G4RP09', 'AR Status', 'P', '/sd/report-ar-status', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);
        using var fresh = new ScratchSchema();
        fresh.ApplySchemaScriptsBefore("9999");
        fresh.Execute(Groups);

        foreach (var schema in new[] { earlier, fresh })
        {
            schema.ApplyScript("Seed", "0778_seed_sys_menu_ar_status_report.sql");
            schema.ApplyScript("Seed", "0778_seed_sys_menu_ar_status_report.sql");
        }

        earlier.Rows(Menus).Should().Equal("G4RP09 /sd/report-ar-status Y");
        fresh.Rows(Menus).Should().Equal("G4RP27 /sd/report-ar-status Y");
    }

    // 0756 (TASK-MM-042): the report gets G4RP11 under the reports group with Full Access for the admin role, once; a database
    // whose G4RP11 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_VatPurchaseMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP11', 'Other Report', 'P', '/mm/report-other', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0756_seed_sys_menu_vat_purchase_report.sql");
            schema.ApplyScript("Seed", "0756_seed_sys_menu_vat_purchase_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP11 /mm/report-vat-purchase Y");
        taken.Rows(Menus).Should().Equal("G4RP11 /mm/report-other");
    }

    // 0760 (TASK-SD-013): the lost sales order report gets G4RP12 under the reports group with Full Access for the admin role,
    // once; a database whose G4RP12 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_LostSalesOrderMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP12', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0760_seed_sys_menu_lost_sales_order_report.sql");
            schema.ApplyScript("Seed", "0760_seed_sys_menu_lost_sales_order_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP12 /sd/report-lost-sales-order Y");
        taken.Rows(Menus).Should().Equal("G4RP12 /sd/report-other");
    }

    // 0738 (TASK-SD-035): a database where earlier builds put AR Receipt on G3SD06 and PDA Issue on G3SD07 gets the codes
    // swapped, so each screen shows its own name; another database gets G3SD07 for AR Receipt; running it again changes nothing
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_ArReceiptMenu_SwapsCodesWithPdaIssue_OrIsAddedOnce()
    {
        using var swapped = new ScratchSchema();
        swapped.ApplySchemaScriptsBefore("9999");
        swapped.Execute("""
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G3SD', 'Sales', 'M', 'sd', 'Y', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT v.code, v.name, 'P', v.path, 'sd', g.id, 'Y', 't', 't'
            FROM sys_menu g, (VALUES ('G3SD06', 'AR Receipt', '/sd/ar-receipt'), ('G3SD07', 'PDA Issue', '/sd/pda-issue')) AS v (code, name, path)
            WHERE g.menu_code = 'G3SD';
            INSERT INTO sys_role_menu (role_id, menu_id, full_access, created_by, updated_by)
            SELECT r.id, m.id, 'Y', 't', 't' FROM sys_role r, sys_menu m WHERE m.program_id = '/sd/pda-issue';
            """);
        using var added = new ScratchSchema();
        added.ApplySchemaScriptsBefore("9999");
        added.Execute("""
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G3SD', 'Sales', 'M', 'sd', 'Y', 't', 't');
            """);

        foreach (var schema in new[] { swapped, added })
        {
            schema.ApplyScript("Seed", "0738_seed_sys_menu_ar_receipt.sql");
            schema.ApplyScript("Seed", "0738_seed_sys_menu_ar_receipt.sql");
        }

        const string Menus = """
            SELECT concat_ws(' ', m.menu_code, m.program_id, rm.full_access)
            FROM sys_menu m LEFT JOIN sys_role_menu rm ON rm.menu_id = m.id
            WHERE m.parent_menu_id IS NOT NULL
            ORDER BY m.menu_code
            """;
        swapped.Rows(Menus).Should().Equal("G3SD06 /sd/pda-issue Y", "G3SD07 /sd/ar-receipt Y");
        added.Rows(Menus).Should().Equal("G3SD07 /sd/ar-receipt Y");
    }

    // 0789 (TASK-MM-029): the stock reconciliation gets menu G2MM15 under Purchasing & Inventory with admin Full Access, once
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_StockReconciliationMenu_IsAddedOnce_WithAdminFullAccess()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore("9999");
        schema.Execute("""
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G2MM', 'Purchasing & Inventory', 'M', 'mm', 'Y', 't', 't');
            """);

        schema.ApplyScript("Seed", "0789_seed_sys_menu_stock_reconciliation.sql");
        schema.ApplyScript("Seed", "0789_seed_sys_menu_stock_reconciliation.sql");

        schema.Rows("""
            SELECT concat_ws(' ', m.menu_code, m.program_id, rm.full_access)
            FROM sys_menu m LEFT JOIN sys_role_menu rm ON rm.menu_id = m.id
            WHERE m.parent_menu_id IS NOT NULL
            ORDER BY m.menu_code
            """).Should().Equal("G2MM15 /mm/stock-reconciliation Y");
    }

    // 0729 (TASK-SD-071): a database where G3SD06 held another program before 0728 gets the PDA Issue menu back
    [DatabaseFact, Trait("Id", "SD-071-IT-01"), Trait("Rule", "BC-BR-214")]
    public void Seed_PdaIssueFix_SetsG3SD06ToThePdaIssueScreen_WhenNoMenuOpensIt()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore("9999");
        schema.Execute("""
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by) VALUES ('G3SD', 'Sales', 'M', 'sd', 'Y', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT 'G3SD06', 'AR Receipt', 'P', '/sd/ar-receipt', 'sd', id, 'Y', 't', 't' FROM sys_menu WHERE menu_code = 'G3SD';
            """);
        schema.ApplyScript("Seed", "0728_seed_sys_menu_pda.sql");

        schema.ApplyScript("Seed", "0729_seed_sys_menu_pda_issue_fix.sql");
        schema.ApplyScript("Seed", "0729_seed_sys_menu_pda_issue_fix.sql");

        schema.Rows("""
            SELECT concat_ws(' ', m.menu_code, m.name, m.program_id, g.menu_code, rm.full_access)
            FROM sys_menu m JOIN sys_menu g ON g.id = m.parent_menu_id
            LEFT JOIN sys_role_menu rm ON rm.menu_id = m.id
            WHERE m.menu_code LIKE 'G3SD0%'
            """).Should().Equal("G3SD06 PDA Issue /sd/pda-issue G3SD Y");
    }

    // 0761 (TASK-SD-015): the report gets G4RP13 under the reports group with Full Access for the admin role, once; a database
    // whose G4RP13 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_CreditMemoReasonMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP13', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0761_seed_sys_menu_credit_memo_reason_report.sql");
            schema.ApplyScript("Seed", "0761_seed_sys_menu_credit_memo_reason_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP13 /sd/report-credit-memo-reason Y");
        taken.Rows(Menus).Should().Equal("G4RP13 /sd/report-other");
    }

    // 0777 (TASK-SD-016): the sales analysis gets G4RP14 under the reports group with Full Access for the admin role, once; a
    // database whose G4RP14 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_SalesAnalysisMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP14', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0777_seed_sys_menu_sales_analysis_report.sql");
            schema.ApplyScript("Seed", "0777_seed_sys_menu_sales_analysis_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP14 /sd/report-sales-by-customer Y");
        taken.Rows(Menus).Should().Equal("G4RP14 /sd/report-other");
    }

    // 0764 (TASK-SD-024): the report gets G4RP16 under the reports group with Full Access for the admin role, once; a database
    // whose G4RP16 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_PeriodSalesMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP16', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0764_seed_sys_menu_period_sales_report.sql");
            schema.ApplyScript("Seed", "0764_seed_sys_menu_period_sales_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP16 /sd/report-period-sales-by-class Y");
        taken.Rows(Menus).Should().Equal("G4RP16 /sd/report-other");
    }

    // 0759 (TASK-SD-044): the customer balance report gets G4RP28 under the reports group with Full Access for the admin role,
    // once; a database whose G4RP28 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_CustomerBalanceMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP28', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0759_seed_sys_menu_customer_balance_report.sql");
            schema.ApplyScript("Seed", "0759_seed_sys_menu_customer_balance_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP28 /sd/report-customer-balance Y");
        taken.Rows(Menus).Should().Equal("G4RP28 /sd/report-other");
    }

    // 0770 (TASK-SD-046): the customer payment list gets G4RP20 under the reports group with Full Access for the admin role, once;
    // a database whose G4RP20 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_CustomerPaymentMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP20', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0770_seed_sys_menu_customer_payment_report.sql");
            schema.ApplyScript("Seed", "0770_seed_sys_menu_customer_payment_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP20 /sd/report-customer-payment Y");
        taken.Rows(Menus).Should().Equal("G4RP20 /sd/report-other");
    }

    // 0773 (TASK-SD-047): the customer statement report gets G4RP23 under the reports group with Full Access for the admin role,
    // once; a database whose G4RP23 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_CustomerStatementMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP23', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0773_seed_sys_menu_customer_statement_report.sql");
            schema.ApplyScript("Seed", "0773_seed_sys_menu_customer_statement_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP23 /sd/report-customer-statement Y");
        taken.Rows(Menus).Should().Equal("G4RP23 /sd/report-other");
    }

    // 0779 (TASK-SD-050): the report gets G4RP19 under the reports group with Full Access for the admin role, once; a database
    // whose G4RP19 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_OpenBalanceMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP19', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0779_seed_sys_menu_open_balance_report.sql");
            schema.ApplyScript("Seed", "0779_seed_sys_menu_open_balance_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP19 /sd/report-open-balance Y");
        taken.Rows(Menus).Should().Equal("G4RP19 /sd/report-other");
    }

    // 0780 (TASK-SD-051): the report gets G4RP29 under the reports group with Full Access for the admin role, once; a database
    // whose G4RP29 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_DailyReportMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP29', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0780_seed_sys_menu_daily_report.sql");
            schema.ApplyScript("Seed", "0780_seed_sys_menu_daily_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP29 /sd/report-daily Y");
        taken.Rows(Menus).Should().Equal("G4RP29 /sd/report-other");
    }

    // 0781 (TASK-SD-052): the report gets G4RP30 under the reports group with Full Access for the admin role, once; a database
    // whose G4RP30 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_MonthlyReportMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP30', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0781_seed_sys_menu_monthly_report.sql");
            schema.ApplyScript("Seed", "0781_seed_sys_menu_monthly_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP30 /sd/report-monthly Y");
        taken.Rows(Menus).Should().Equal("G4RP30 /sd/report-other");
    }

    // 0782 (TASK-SD-057): the customer center gets G4RP31 under the reports group with Full Access for the admin role, once; a
    // database whose G4RP31 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_CustomerCenterMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP31', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0782_seed_sys_menu_customer_center_report.sql");
            schema.ApplyScript("Seed", "0782_seed_sys_menu_customer_center_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP31 /sd/report-customer-center Y");
        taken.Rows(Menus).Should().Equal("G4RP31 /sd/report-other");
    }

    // 0783 (TASK-SD-058): the customer list gets G4RP32 under the reports group with Full Access for the admin role, once; a
    // database whose G4RP32 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_CustomerListMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP32', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0783_seed_sys_menu_customer_list_report.sql");
            schema.ApplyScript("Seed", "0783_seed_sys_menu_customer_list_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP32 /sd/report-customer-list Y");
        taken.Rows(Menus).Should().Equal("G4RP32 /sd/report-other");
    }

    // 0784 (TASK-SD-060): the customer upload screen gets G3SD13 under the sales group with Full Access for the admin role, once; a
    // database whose G3SD13 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_CustomerUploadMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
    {
        const string Groups = """
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G3SD', 'Sales', 'M', 'sd', 'Y', 't', 't');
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
            SELECT 'G3SD13', 'Other Screen', 'P', '/sd/other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G3SD';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0784_seed_sys_menu_customer_upload.sql");
            schema.ApplyScript("Seed", "0784_seed_sys_menu_customer_upload.sql");
        }

        fresh.Rows(Menus).Should().Equal("G3SD13 /sd/customer-upload Y");
        taken.Rows(Menus).Should().Equal("G3SD13 /sd/other");
    }

    // 0785 (TASK-SD-061): the US Sales Tax report gets G4RP33 under the reports group with Full Access for the admin role, once; a
    // database whose G4RP33 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_SalesTaxMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP33', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0785_seed_sys_menu_sales_tax_report.sql");
            schema.ApplyScript("Seed", "0785_seed_sys_menu_sales_tax_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP33 /sd/report-sales-tax Y");
        taken.Rows(Menus).Should().Equal("G4RP33 /sd/report-other");
    }

    // 0786 (TASK-SD-062): the KR sales VAT report gets G4RP34 under the reports group with Full Access for the admin role, once; a
    // database whose G4RP34 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_VatSalesMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP34', 'Other Report', 'P', '/sd/report-other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0786_seed_sys_menu_vat_sales_report.sql");
            schema.ApplyScript("Seed", "0786_seed_sys_menu_vat_sales_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP34 /sd/report-vat-sales Y");
        taken.Rows(Menus).Should().Equal("G4RP34 /sd/report-other");
    }

    // 0797 (TASK-MM-024): the vendor balance report screen gets G4RP37 under the reports group with Full Access for the admin role, once; a
    // database whose G4RP37 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_VendorBalanceMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP37', 'Other Screen', 'P', '/mm/other', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0797_seed_sys_menu_vendor_balance_report.sql");
            schema.ApplyScript("Seed", "0797_seed_sys_menu_vendor_balance_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP37 /mm/report-vendor-balance Y");
        taken.Rows(Menus).Should().Equal("G4RP37 /mm/other");
    }

    // 0798 (TASK-MM-032): the AP aging report screen gets G4RP05 under the reports group with Full Access for the admin role, once; a
    // database whose G4RP05 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_ApAgingMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP05', 'Other Screen', 'P', '/mm/other', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0798_seed_sys_menu_ap_aging_report.sql");
            schema.ApplyScript("Seed", "0798_seed_sys_menu_ap_aging_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP05 /mm/report-ap-aging Y");
        taken.Rows(Menus).Should().Equal("G4RP05 /mm/other");
    }

    // 0794 (TASK-MM-015): the inventory closing gets G2MM17 and its cancel G2MM18 under the purchasing group with Full Access for the
    // admin role, once; a database whose G2MM17 is another screen's keeps that screen and still gets the cancel
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214"), Trait("Rule", "MM-BR-415")]
    public void Seed_InventoryClosingMenus_AreAddedOnce_AndNeverTakeAnotherScreensCode()
    {
        const string Groups = """
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G2MM', 'Purchasing & Inventory', 'M', 'mm', 'Y', 't', 't');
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
            SELECT 'G2MM17', 'Other Screen', 'P', '/mm/other', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G2MM';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0794_seed_sys_menu_inventory_closing.sql");
            schema.ApplyScript("Seed", "0794_seed_sys_menu_inventory_closing.sql");
        }

        fresh.Rows(Menus).Should().Equal("G2MM17 /mm/inventory-closing Y", "G2MM18 /mm/inventory-closing-cancel Y");
        taken.Rows(Menus).Should().Equal("G2MM17 /mm/other", "G2MM18 /mm/inventory-closing-cancel Y");
    }

    // 0792 (TASK-MM-003): the purchase simulation screen gets G2MM19 under the purchasing group with Full Access for the admin role,
    // once; a database whose G2MM19 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_PurchaseSimulationMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
    {
        const string Groups = """
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G2MM', 'Purchasing & Inventory', 'M', 'mm', 'Y', 't', 't');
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
            SELECT 'G2MM19', 'Other Screen', 'P', '/mm/other', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G2MM';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0792_seed_sys_menu_purchase_simulation.sql");
            schema.ApplyScript("Seed", "0792_seed_sys_menu_purchase_simulation.sql");
        }

        fresh.Rows(Menus).Should().Equal("G2MM19 /mm/purchase-simulation Y");
        taken.Rows(Menus).Should().Equal("G2MM19 /mm/other");
    }

    // 0793 (TASK-MM-013): the back order list screen gets G2MM16 under the purchasing group with Full Access for the admin role, once; a
    // database whose G2MM16 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_BackOrdersMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
    {
        const string Groups = """
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G2MM', 'Purchasing & Inventory', 'M', 'mm', 'Y', 't', 't');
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
            SELECT 'G2MM16', 'Other Screen', 'P', '/mm/other', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G2MM';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0793_seed_sys_menu_back_order_list.sql");
            schema.ApplyScript("Seed", "0793_seed_sys_menu_back_order_list.sql");
        }

        fresh.Rows(Menus).Should().Equal("G2MM16 /mm/back-order-list Y");
        taken.Rows(Menus).Should().Equal("G2MM16 /mm/other");
    }

    // 0796 (TASK-MM-020): the inventory aging report screen gets G4RP36 under the reports group with Full Access for the admin role, once; a
    // database whose G4RP36 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_InventoryAgingMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP36', 'Other Screen', 'P', '/mm/other', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0796_seed_sys_menu_inventory_aging_report.sql");
            schema.ApplyScript("Seed", "0796_seed_sys_menu_inventory_aging_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP36 /mm/report-inventory-aging Y");
        taken.Rows(Menus).Should().Equal("G4RP36 /mm/other");
    }

    // 0795 (TASK-MM-017): the item stock list report screen gets G4RP35 under the reports group with Full Access for the admin role, once; a
    // database whose G4RP35 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_ItemListMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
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
            SELECT 'G4RP35', 'Other Screen', 'P', '/mm/other', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G4RP';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0795_seed_sys_menu_item_list_report.sql");
            schema.ApplyScript("Seed", "0795_seed_sys_menu_item_list_report.sql");
        }

        fresh.Rows(Menus).Should().Equal("G4RP35 /mm/report-item-list Y");
        taken.Rows(Menus).Should().Equal("G4RP35 /mm/other");
    }

    // 0799 (TASK-BC-039): the cart contents screen gets G3SD17 under the sales group with Full Access for the admin role, once; a
    // database whose G3SD17 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_CartContentsMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
    {
        const string Groups = """
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G3SD', 'Sales', 'M', 'sd', 'Y', 't', 't');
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
            SELECT 'G3SD17', 'Other Screen', 'P', '/sd/other', 'sd', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G3SD';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0799_seed_sys_menu_cart_detail.sql");
            schema.ApplyScript("Seed", "0799_seed_sys_menu_cart_detail.sql");
        }

        fresh.Rows(Menus).Should().Equal("G3SD17 /bc/cart-detail Y");
        taken.Rows(Menus).Should().Equal("G3SD17 /sd/other");
    }

    // 0800 (TASK-BC-036): the set item download screen gets G1BA14 under the master data group with Full Access for the admin role, once; a
    // database whose G1BA14 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_SetItemDownloadMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
    {
        const string Groups = """
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G1BA', 'Master Data', 'M', 'bc', 'Y', 't', 't');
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
            SELECT 'G1BA14', 'Other Screen', 'P', '/bc/other', 'bc', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G1BA';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0800_seed_sys_menu_set_item_download.sql");
            schema.ApplyScript("Seed", "0800_seed_sys_menu_set_item_download.sql");
        }

        fresh.Rows(Menus).Should().Equal("G1BA14 /bc/set-item-download Y");
        taken.Rows(Menus).Should().Equal("G1BA14 /bc/other");
    }

    // 0801 (TASK-MM-041): the vendor upload screen gets G2MM20 under the purchasing group with Full Access for the admin role, once;
    // a database whose G2MM20 is another screen's keeps that screen and gets no second menu
    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_VendorUploadMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
    {
        const string Groups = """
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G2MM', 'Purchasing & Inventory', 'M', 'mm', 'Y', 't', 't');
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
            SELECT 'G2MM20', 'Other Screen', 'P', '/mm/other', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G2MM';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0801_seed_sys_menu_vendor_upload.sql");
            schema.ApplyScript("Seed", "0801_seed_sys_menu_vendor_upload.sql");
        }

        fresh.Rows(Menus).Should().Equal("G2MM20 /mm/vendor-upload Y");
        taken.Rows(Menus).Should().Equal("G2MM20 /mm/other");
    }

    [DatabaseFact, Trait("Id", "CORE-059-IT-02"), Trait("Rule", "BC-BR-214")]
    public void Seed_PurchaseRequestMenu_IsAddedOnce_AndNeverTakesAnotherScreensCode()
    {
        const string Groups = """
            INSERT INTO sys_role (role_code, created_by, updated_by) VALUES ('admin', 't', 't');
            INSERT INTO sys_menu (menu_code, name, type, module, valid_flag, created_by, updated_by)
            VALUES ('G2MM', 'Purchasing & Inventory', 'M', 'mm', 'Y', 't', 't');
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
            SELECT 'G2MM21', 'Other Screen', 'P', '/mm/other', 'mm', id, 'Y', 't', 't'
            FROM sys_menu WHERE menu_code = 'G2MM';
            """);

        foreach (var schema in new[] { fresh, taken })
        {
            schema.ApplyScript("Seed", "0802_seed_sys_menu_purchase_request.sql");
            schema.ApplyScript("Seed", "0802_seed_sys_menu_purchase_request.sql");
        }

        fresh.Rows(Menus).Should().Equal("G2MM21 /mm/purchase-request Y");
        taken.Rows(Menus).Should().Equal("G2MM21 /mm/other");
    }
}
