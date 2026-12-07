using FluentAssertions;
using Npgsql;

namespace QuroERP.Database.Tests;

/// <summary>
/// 0437_bc_company_default_billing_flow (TASK-CORE-026, BC-BR-316): the company billing mode becomes the default billing flow with
/// three values, and shipments keep the billing flow they were saved with (SD-BR-174). Real PostgreSQL; each test works in its own schema.
/// </summary>
public class DefaultBillingFlowMigrationTests
{
    private const string Script = "0437_bc_company_default_billing_flow.sql";

    [DatabaseFact, Trait("Id", "BC-UT-316"), Trait("Rule", "BC-BR-316")]
    public void BillingModes_BecomeBillingFlows_AndOnlyTheThreeFlowsAreAllowed()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);
        schema.Execute("""
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, billing_mode, created_by, updated_by)
            VALUES ('WITH', 'With', 'US', 'USD', 'en', 'America/New_York', 'WITH_SHIPMENT', 't', 't'),
                   ('SEP', 'Separate', 'US', 'USD', 'en', 'America/New_York', 'SEPARATE', 't', 't');
            """);

        schema.ApplySchemaScript(Script);
        schema.Execute("""
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('NEW', 'New', 'US', 'USD', 'en', 'America/New_York', 't', 't');
            UPDATE bc_company SET default_billing_flow = 'BILL_THEN_SHIP' WHERE company_code = 'NEW';
            """);
        var oldValue = () => schema.Execute("UPDATE bc_company SET default_billing_flow = 'SEPARATE' WHERE company_code = 'NEW'");

        schema.Rows("SELECT company_code || '=' || default_billing_flow FROM bc_company WHERE company_code IN ('WITH', 'SEP', 'NEW') ORDER BY company_code")
            .Should().Equal("NEW=BILL_THEN_SHIP", "SEP=SHIP_THEN_BILL", "WITH=SHIP_AND_BILL");
        oldValue.Should().Throw<PostgresException>().Which.ConstraintName.Should().Be("ck_bc_company_default_billing_flow");
    }

    [DatabaseFact, Trait("Id", "BC-UT-316"), Trait("Rule", "SD-BR-174")]
    public void NewCompanies_DefaultToShipAndBill_AndShipmentsStillNeedAFlow()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);
        schema.ApplySchemaScript(Script);
        schema.Execute("""
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('DEF', 'Default', 'US', 'USD', 'en', 'America/New_York', 't', 't');
            """);

        schema.Rows("SELECT default_billing_flow FROM bc_company WHERE company_code = 'DEF'").Should().Equal("SHIP_AND_BILL");
        schema.Rows("""
            SELECT is_nullable || ' ' || data_type FROM information_schema.columns
            WHERE table_schema = current_schema() AND table_name = 'sd_shipment' AND column_name = 'billing_flow'
            """).Should().Equal("NO character varying");
    }
}
