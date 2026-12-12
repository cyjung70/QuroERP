using FluentAssertions;
using Npgsql;

namespace QuroERP.Database.Tests;

/// <summary>
/// 0445_vat_tax_included (TASK-CORE-079, BC-BR-504, BC-BR-555): the price-included flag moves from the tax code to the document.
/// Real PostgreSQL; each test works in its own schema with quotations and purchase orders of one company.
/// </summary>
public class VatTaxIncludedMigrationTests
{
    private const string Script = "0445_vat_tax_included.sql";

    private const string Flags = """
        SELECT doc FROM (
            SELECT quotation_no || '=' || tax_included AS doc FROM sd_quotation
            UNION ALL SELECT po_no || '=' || tax_included FROM mm_purchase_order) d
        ORDER BY doc
        """;

    [DatabaseFact, Trait("Id", "BC-UT-555"), Trait("Rule", "BC-BR-555"), Trait("Rule", "BC-BR-504")]
    public void TaxedLines_DecideTheDocument_ExemptLinesDoNotCount_AndTheTaxCodeFlagGoes()
    {
        using var schema = Before(
            """
            CALL add_quotation('QT1', 'INC', 'INC');
            CALL add_quotation('QT2', 'EXC', 'EXC');
            CALL add_quotation('QT3', 'INC', 'EXEMPT');
            CALL add_quotation('QT4', 'EXEMPT', 'EXEMPT');
            CALL add_order('PO1', 'INC', 'INC');
            CALL add_order('PO2', 'EXC', 'EXEMPT');
            """);

        schema.ApplySchemaScript(Script);

        schema.Rows(Flags).Should().Equal("PO1=true", "PO2=false", "QT1=true", "QT2=false", "QT3=true", "QT4=false");
        // Saved amounts stay (BC-BR-555)
        schema.Rows("SELECT DISTINCT supply_amt || ' ' || tax_amt FROM mm_purchase_order_line").Should().Equal("1000 100");
        PriceIncluded(schema).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "BC-UT-555"), Trait("Rule", "BC-BR-555")]
    public void MixedDocuments_AreListed_AndNothingChanges()
    {
        using var schema = Before(
            """
            CALL add_quotation('QT1', 'INC', 'INC');
            CALL add_quotation('QT2', 'INC', 'EXC');
            CALL add_order('PO1', 'EXC', 'INC');
            """);

        var apply = () => schema.ApplySchemaScript(Script);

        var error = apply.Should().Throw<PostgresException>().Which.MessageText;
        error.Should().Contain("quotation QT2").And.Contain("purchase order PO1").And.NotContain("QT1");
        PriceIncluded(schema).Should().Equal("price_included");
        schema.Rows("SELECT quotation_no FROM sd_quotation WHERE tax_included").Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "BC-UT-555"), Trait("Rule", "BC-BR-504")]
    public void ANewDatabase_HasNoDocuments_AndPartnersHaveNoDefault()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);

        schema.ApplySchemaScript(Script);

        schema.Rows("""
            SELECT table_name || ' ' || is_nullable FROM information_schema.columns
            WHERE table_schema = current_schema() AND column_name = 'tax_included' ORDER BY table_name
            """).Should().Equal(
            "bc_customer YES", "bc_vendor YES", "mm_goods_receipt NO", "mm_purchase_order NO", "mm_supplier_invoice NO", "sd_quotation NO",
            "sd_sales_invoice NO", "sd_sales_order NO");
    }

    private static List<string> PriceIncluded(ScratchSchema schema) => schema.Rows("""
        SELECT column_name FROM information_schema.columns
        WHERE table_schema = current_schema() AND table_name = 'bc_tax_code' AND column_name = 'price_included'
        """);

    // The schema before the script: a KR company, a price-included, a price-excluded and an exempt code, and documents of two lines
    private static ScratchSchema Before(string documents)
    {
        var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);
        schema.Execute("""
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('VAT', 'Vat', 'KR', 'KRW', 'ko', 'Asia/Seoul', 't', 't');
            CREATE FUNCTION vat_company() RETURNS bigint LANGUAGE sql AS $$ SELECT id FROM bc_company WHERE company_code = 'VAT' $$;
            INSERT INTO bc_business_place (company_id, business_place_code, business_place_name, created_by, updated_by)
            SELECT vat_company(), 'VAT', 'Vat', 't', 't';
            INSERT INTO bc_customer (company_id, c_name, created_by, updated_by) VALUES (vat_company(), 'Customer', 't', 't');
            INSERT INTO bc_item (company_id, item_cd, item_name, type, created_by, updated_by) VALUES (vat_company(), 'ITEM', 'Item', 'INVENTORY', 't', 't');
            INSERT INTO bc_tax_code (company_id, tax_code, tax_kind, rate, price_included, created_by, updated_by)
            VALUES (vat_company(), 'INC', 'VAT_STANDARD', 10, true, 't', 't'), (vat_company(), 'EXC', 'VAT_STANDARD', 10, false, 't', 't'),
                   (vat_company(), 'EXEMPT', 'VAT_EXEMPT', 0, false, 't', 't');
            CREATE PROCEDURE add_quotation(no text, code1 text, code2 text) LANGUAGE plpgsql AS $$
            DECLARE doc bigint;
            BEGIN
                INSERT INTO sd_quotation (company_id, quotation_no, customer_id, quotation_dt, valid_to, currency_code, exchange_rate, business_place_id, created_by, updated_by)
                SELECT vat_company(), no, c.id, DATE '2026-12-01', DATE '2026-12-31', 'KRW', 1, p.id, 't', 't'
                FROM bc_customer c, bc_business_place p WHERE c.company_id = vat_company() AND p.company_id = vat_company() AND p.business_place_code = 'VAT' RETURNING id INTO doc;
                INSERT INTO sd_quotation_line (company_id, quotation_id, seq, item_id, qty, prc, tax_code_id, created_by, updated_by)
                SELECT vat_company(), doc, v.seq, i.id, 1, 1000, t.id, 't', 't'
                FROM (VALUES (1, code1), (2, code2)) v(seq, code) JOIN bc_tax_code t ON t.tax_code = v.code AND t.company_id = vat_company()
                JOIN bc_item i ON i.company_id = vat_company();
            END $$;
            CREATE PROCEDURE add_order(no text, code1 text, code2 text) LANGUAGE plpgsql AS $$
            DECLARE doc bigint;
            BEGIN
                INSERT INTO mm_purchase_order (company_id, po_no, currency_code, exchange_rate, business_place_id, created_by, updated_by)
                SELECT vat_company(), no, 'KRW', 1, id, 't', 't' FROM bc_business_place WHERE company_id = vat_company() AND business_place_code = 'VAT' RETURNING id INTO doc;
                INSERT INTO mm_purchase_order_line (company_id, purchase_order_id, seq, tax_code_id, supply_amt, tax_amt, created_by, updated_by)
                SELECT vat_company(), doc, v.seq, t.id, 1000, 100, 't', 't'
                FROM (VALUES (1, code1), (2, code2)) v(seq, code) JOIN bc_tax_code t ON t.tax_code = v.code AND t.company_id = vat_company();
            END $$;
            """);
        schema.Execute(documents);
        return schema;
    }
}
