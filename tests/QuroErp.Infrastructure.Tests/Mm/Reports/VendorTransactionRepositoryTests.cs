using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm.Reports;

/// <summary>
/// Vendor transaction reads on real PostgreSQL (MM-UC-027, TASK-MM-039). Each test writes its own vendors with a purchase order,
/// goods receipts, a supplier invoice, a Debit Memo and a payment in one transaction that is rolled back, then reads them with the
/// repository and the rules the service uses.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class VendorTransactionRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly From = new(2026, 11, 1);
    private static readonly DateOnly To = new(2026, 11, 30);

    private IVendorTransactionRepository Repository => db.Get<IVendorTransactionRepository>();

    [DatabaseFact, Trait("Id", "MM-UT-976"), Trait("Id", "MM-UC-027-T01"), Trait("Rule", "MM-BR-976")]
    public async Task TheFiveTypes_AreRead_WithoutCancelledVoidOrExpenseDocuments_OrOtherVendors()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = VendorTransactionReport.Order(await Repository.FindAsync(new(data.Vendor, From, To), db.Company.CompanyId, tx, None));

        rows.Select(r => (r.TransType, r.TransNo, r.TransDt, r.Amount, r.CurrencyCode)).Should().Equal(
            ("PY", data.Prefix + "PY", To, 900m, "USD"),
            ("VR", data.Prefix + "DM", new DateOnly(2026, 11, 20), -100m, "USD"),
            ("GR", data.Prefix + "GR", new DateOnly(2026, 11, 5), 1000m, "USD"),
            ("SI", data.Prefix + "SI", new DateOnly(2026, 11, 5), 1000m, "USD"),
            ("PO", data.Prefix + "PO", From, 1000m, "USD"));
        rows.Select(r => r.TransType).Distinct().Should().BeEquivalentTo(VendorTransactionType.All);
        (await Repository.FindVendorNameAsync(data.Vendor, db.Company.CompanyId, tx, None)).Should().Be(data.Prefix + "V");
    }

    [DatabaseFact, Trait("Id", "MM-UT-976"), Trait("Id", "MM-UC-027-T02"), Trait("Rule", "MM-BR-976")]
    public async Task ThePeriodBoundaries_AreIncluded_AndTheDaysAround_Are_Not()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var inside = await Repository.FindAsync(new(data.Vendor, From, To), db.Company.CompanyId, tx, None);
        var narrow = await Repository.FindAsync(new(data.Vendor, From.AddDays(1), To.AddDays(-1)), db.Company.CompanyId, tx, None);

        inside.Select(r => r.TransNo).Should().NotContain([data.Prefix + "PO0", data.Prefix + "PY1"])
            .And.Contain([data.Prefix + "PO", data.Prefix + "PY"]);
        narrow.Select(r => r.TransNo).Should().NotContain([data.Prefix + "PO", data.Prefix + "PY"]);
    }

    [DatabaseFact, Trait("Id", "MM-UT-976")]
    public async Task AnotherCompany_ReadsNothing_AndHasNoSuchVendor()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);
        var other = db.Company.CompanyId + 1_000_000;

        (await Repository.FindAsync(new(data.Vendor, From, To), other, tx, None)).Should().BeEmpty();
        (await Repository.FindVendorNameAsync(data.Vendor, other, tx, None)).Should().BeNull();
    }

    private sealed record Seeded(string Prefix, long Vendor);

    // The vendor: a purchase order on the first day and one the day before, a cancelled one; an item receipt, a void (total 0)
    // and an expense receipt; a supplier invoice, a void one and a Debit Memo stored negative; a payment on the last day and one
    // the day after. Another vendor has a purchase order in the period.
    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "VT" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var (vendor, other) = await tx.Connection!.QuerySingleAsync<(long, long)>(
            """
            WITH a AS (INSERT INTO bc_vendor (v_name, currency_code, created_by, updated_by) VALUES (@prefix || 'V', 'USD', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_vendor (v_name, currency_code, created_by, updated_by) VALUES (@prefix || 'W', 'USD', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b)
            """,
            new { prefix }, tx);

        await PurchaseOrderAsync(tx, vendor, prefix + "PO", From, "PO", 1000m);
        await PurchaseOrderAsync(tx, vendor, prefix + "PO0", From.AddDays(-1), "PO", 10m);
        await PurchaseOrderAsync(tx, vendor, prefix + "POC", From.AddDays(2), "CN", 20m);
        await PurchaseOrderAsync(tx, other, prefix + "POW", From.AddDays(2), "PO", 30m);
        await GoodsReceiptAsync(tx, vendor, prefix + "GR", new(2026, 11, 5), "ITEM", 1000m);
        await GoodsReceiptAsync(tx, vendor, prefix + "GRV", new(2026, 11, 6), "ITEM", 0m);
        await GoodsReceiptAsync(tx, vendor, prefix + "GRE", new(2026, 11, 6), "EXPENSE", 40m);
        await InvoiceAsync(tx, vendor, prefix + "SI", "INV", "OP", new(2026, 11, 5), 1000m);
        await InvoiceAsync(tx, vendor, prefix + "SIV", "INV", "VO", new(2026, 11, 6), 0m);
        await InvoiceAsync(tx, vendor, prefix + "DM", "DM", "OP", new(2026, 11, 20), -100m);
        await PaymentAsync(tx, vendor, prefix + "PY", To, 900m);
        await PaymentAsync(tx, vendor, prefix + "PY1", To.AddDays(1), 50m);
        return new Seeded(prefix, vendor);
    }

    private static Task<int> PurchaseOrderAsync(IDbTransaction tx, long vendor, string no, DateOnly day, string status, decimal total) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO mm_purchase_order (po_no, status, vendor_id, po_dt, tot_po_amt, currency_code, exchange_rate, business_place_id,
                                           created_by, updated_by)
            SELECT @no, @status, @vendor, @day, @total, 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
            """,
            new { no, status, vendor, day, total }, tx);

    private static Task<int> GoodsReceiptAsync(IDbTransaction tx, long vendor, string no, DateOnly day, string type, decimal total) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO mm_goods_receipt (gr_no, type, vendor_id, gr_dt, tot_gr_amt, warehouse_id, currency_code, exchange_rate,
                                          business_place_id, created_by, updated_by)
            SELECT @no, @type, @vendor, @day, @total, (SELECT id FROM bc_warehouse WHERE is_default), 'USD', 1, id, 't', 't'
            FROM bc_business_place WHERE is_default
            """,
            new { no, type, vendor, day, total }, tx);

    private static Task<int> InvoiceAsync(IDbTransaction tx, long vendor, string no, string type, string status, DateOnly day, decimal total) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO mm_supplier_invoice (invoice_no, type, vendor_id, business_place_id, ref_no, invoice_dt, due_dt, currency_code,
                                             exchange_rate, supply_amt, tot_amt, tot_base_amt, bal_amt, status, created_by, updated_by)
            SELECT @no, @type, @vendor, id, 'R' || @no, @day, @day, 'USD', 1, @total, @total, @total, @total, @status, 't', 't'
            FROM bc_business_place WHERE is_default
            """,
            new { no, type, vendor, day, total, status }, tx);

    private static Task<int> PaymentAsync(IDbTransaction tx, long vendor, string no, DateOnly day, decimal amount) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO mm_ap_payment (cls_ap_no, vendor_id, pay_method, cls_dt, total_amt, pay_amt, currency_code, exchange_rate,
                                       business_place_id, created_by, updated_by)
            SELECT @no, @vendor, 'CHECK', @day, @amount, @amount, 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
            """,
            new { no, vendor, day, amount }, tx);
}
