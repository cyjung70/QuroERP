using FluentAssertions;
using Npgsql;

namespace QuroERP.Database.Tests;

/// <summary>
/// 0435_mm_ap_clear_supplier_invoice (TASK-MM-030, MM-BR-953): payment lines name supplier invoices, once per payment, and the
/// script stops when old lines that name goods receipts exist. Real PostgreSQL; each test works in its own schema.
/// </summary>
public class ApClearSupplierInvoiceMigrationTests
{
    private const string Script = "0435_mm_ap_clear_supplier_invoice.sql";

    private const string Payment = """
        INSERT INTO bc_vendor (v_name, currency_code, created_by, updated_by) VALUES ('Vendor', 'USD', 't', 't');
        INSERT INTO mm_ap_payment (cls_ap_no, vendor_id, pay_method, cls_dt, currency_code, exchange_rate, business_place_id, created_by, updated_by)
        SELECT 'CP2612000001', (SELECT id FROM bc_vendor), 'CHECK', '2026-12-04', 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default;
        """;

    [DatabaseFact, Trait("Id", "MM-UT-953"), Trait("Rule", "MM-BR-953")]
    public void ALine_NamesASupplierInvoice_OncePerPayment()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);
        schema.ApplySchemaScript(Script);
        schema.Execute(Payment + """
            INSERT INTO mm_supplier_invoice (invoice_no, vendor_id, business_place_id, ref_no, invoice_dt, due_dt, currency_code, exchange_rate,
                                             created_by, updated_by)
            SELECT 'VI1', (SELECT id FROM bc_vendor), id, 'INV-1', '2026-11-20', '2026-11-20', 'USD', 1, 't', 't'
            FROM bc_business_place WHERE is_default;
            INSERT INTO mm_ap_clear (ap_payment_id, seq, supplier_invoice_id, cls_dt, cls_amt, created_by, updated_by)
            SELECT (SELECT id FROM mm_ap_payment), 1, id, '2026-12-04', 10, 't', 't' FROM mm_supplier_invoice;
            """);

        var twice = () => schema.Execute("""
            INSERT INTO mm_ap_clear (ap_payment_id, seq, supplier_invoice_id, cls_dt, cls_amt, created_by, updated_by)
            SELECT (SELECT id FROM mm_ap_payment), 2, id, '2026-12-04', 5, 't', 't' FROM mm_supplier_invoice;
            """);
        var noInvoice = () => schema.Execute("""
            INSERT INTO mm_ap_clear (ap_payment_id, seq, cls_dt, cls_amt, created_by, updated_by)
            SELECT id, 3, '2026-12-04', 5, 't', 't' FROM mm_ap_payment;
            """);

        twice.Should().Throw<PostgresException>().Which.ConstraintName.Should().Be("uq_mm_ap_clear_ap_payment_id_supplier_invoice_id");
        noInvoice.Should().Throw<PostgresException>().Which.SqlState.Should().Be(PostgresErrorCodes.NotNullViolation);
    }

    [DatabaseFact, Trait("Id", "MM-UT-953")]
    public void OldLinesThatNameGoodsReceipts_StopTheScript()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);
        schema.Execute(Payment + """
            INSERT INTO mm_ap_clear (ap_payment_id, seq, cls_dt, cls_amt, created_by, updated_by)
            SELECT id, 1, '2026-12-04', 5, 't', 't' FROM mm_ap_payment;
            """);

        var apply = () => schema.ApplySchemaScript(Script);

        apply.Should().Throw<PostgresException>().Which.MessageText.Should().Contain("MM-BR-953");
    }
}
