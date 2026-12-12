using FluentAssertions;

namespace QuroERP.Database.Tests;

/// <summary>
/// 0444_vendor_price_upper_case (TASK-BC-030): vendor and purchase price groups become trimmed upper case (MM-BR-854, MM-BR-901).
/// Real PostgreSQL; each test works in its own schema.
/// </summary>
public class VendorPriceUpperCaseMigrationTests
{
    private const string Script = "0444_vendor_price_upper_case.sql";

    [DatabaseFact, Trait("Id", "BC-030-IT-01"), Trait("Rule", "MM-BR-901")]
    public void PurchasePriceGroups_BecomeUpperCase_AndACollisionKeepsTheUpperCaseRow()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);
        schema.Execute("""
            INSERT INTO bc_item (id, item_cd, created_by, updated_by) VALUES (1, 'A', 't', 't'), (2, 'B', 't', 't'), (3, 'C', 't', 't');
            INSERT INTO bc_purchase_price (vendor_price, item_id, purchase_prc, created_by, updated_by, updated_at) VALUES
                ('vp1 ', 1, 1, 't', 't', '2026-12-02'),
                ('VP1', 1, 2, 't', 't', '2026-12-01'),
                ('vp2', 2, 3, 't', 't', '2026-12-01'),
                (' Vp2', 2, 4, 't', 't', '2026-12-02'),
                ('Maple Leaf Supply', 3, 5, 't', 't', '2026-12-01');
            """);

        schema.ApplySchemaScript(Script);

        schema.Rows("SELECT concat_ws(' ', vendor_price, item_id, purchase_prc::int) FROM bc_purchase_price ORDER BY item_id")
            .Should().Equal("VP1 1 2", "VP2 2 4", "MAPLE LEAF SUPPLY 3 5");
    }

    [DatabaseFact, Trait("Id", "BC-030-IT-02"), Trait("Rule", "MM-BR-854")]
    public void VendorPriceGroups_BecomeUpperCase()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);
        schema.Execute("""
            INSERT INTO bc_vendor (v_name, vendor_price, created_by, updated_by) VALUES
                ('ACME', ' Whole Sale ', 't', 't'), ('BETA', 'BETA', 't', 't'), ('GAMMA', NULL, 't', 't');
            """);

        schema.ApplySchemaScript(Script);

        schema.Rows("SELECT concat_ws(' ', v_name, coalesce(vendor_price, '-')) FROM bc_vendor ORDER BY v_name")
            .Should().Equal("ACME WHOLE SALE", "BETA BETA", "GAMMA -");
    }
}
