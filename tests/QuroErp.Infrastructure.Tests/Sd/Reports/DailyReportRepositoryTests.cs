using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.Reports;

/// <summary>
/// Daily report reads on real PostgreSQL (SD-UC-042, TASK-SD-051). Each test writes its own customer and vendor with an invoice, a
/// Credit Memo, a goods receipt, a payment and a receipt on the day, and others on the day before or void, in one transaction that is
/// rolled back. Only the rows of the seeded partners are checked, so other data of the day does not matter.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class DailyReportRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2031, 3, 17);

    private IDailyReportRepository Repository => db.Get<IDailyReportRepository>();

    [DatabaseFact, Trait("Id", "SD-UT-810"), Trait("Id", "SD-UC-042-T01"), Trait("Id", "SD-UC-042-T02"), Trait("Rule", "SD-BR-810")]
    public async Task TheDay_GivesTheFiveTypesByDocumentDate_WithoutVoidDocuments()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = DailyReport.Rows(Mine(await Repository.FindAsync(Day, db.Company.CompanyId, tx, None), data));

        rows.Select(r => (r.TransType, r.TransNo, r.PartnerName, r.CurrencyCode, r.Amount)).Should().Equal(
            ("IV", data.Prefix + "IV", data.Customer, "USD", 500m),
            ("CM", data.Prefix + "CM", data.Customer, "USD", -30m),
            ("GR", data.Prefix + "GR", data.Vendor, "USD", 450m),
            ("PY", data.Prefix + "PY", data.Vendor, "USD", 280m),
            ("CR", data.Prefix + "CR", data.Customer, "USD", 150m));

        // SD-UC-042-T02: the documents of the day before are that day's, not this day's
        var before = Mine(await Repository.FindAsync(Day.AddDays(-1), db.Company.CompanyId, tx, None), data);
        before.Select(r => r.TransNo).Should().BeEquivalentTo(data.Prefix + "IV0", data.Prefix + "GR0", data.Prefix + "PY0", data.Prefix + "CR0");
    }

    [DatabaseFact, Trait("Id", "SD-UT-810"), Trait("Rule", "SD-BR-810")]
    public async Task AnotherCompany_ReadsNoDocument()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        Mine(await Repository.FindAsync(Day, db.Company.CompanyId + 1_000_000, tx, None), data).Should().BeEmpty();
    }

    private static List<DailyTransaction> Mine(IEnumerable<DailyTransaction> rows, Seeded data) =>
        [.. rows.Where(r => r.TransNo.StartsWith(data.Prefix, StringComparison.Ordinal))];

    private sealed record Seeded(string Prefix, string Customer, string Vendor);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "DR" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var (customerName, vendorName) = (prefix + "C", prefix + "V");
        var customer = await tx.Connection!.QuerySingleAsync<long>(
            "INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@customerName, 't', 't') RETURNING id", new { customerName }, tx);
        var vendor = await tx.Connection!.QuerySingleAsync<long>(
            "INSERT INTO bc_vendor (v_name, currency_code, created_by, updated_by) VALUES (@vendorName, 'USD', 't', 't') RETURNING id",
            new { vendorName }, tx);

        await InvoiceAsync(tx, customer, prefix + "IV", "IV", "OP", Day, 500m);
        await InvoiceAsync(tx, customer, prefix + "CM", "CM", "OP", Day, -30m);
        await InvoiceAsync(tx, customer, prefix + "VO", "IV", "VO", Day, 90m);
        await InvoiceAsync(tx, customer, prefix + "IV0", "IV", "OP", Day.AddDays(-1), 70m);
        await GoodsReceiptAsync(tx, vendor, prefix + "GR", Day, 450m);
        await GoodsReceiptAsync(tx, vendor, prefix + "GRV", Day, 0m);
        await GoodsReceiptAsync(tx, vendor, prefix + "GR0", Day.AddDays(-1), 40m);
        await PaymentAsync(tx, vendor, prefix + "PY", Day, 280m);
        await PaymentAsync(tx, vendor, prefix + "PY0", Day.AddDays(-1), 20m);
        await ReceiptAsync(tx, customer, prefix + "CR", Day, 150m);
        await ReceiptAsync(tx, customer, prefix + "CR0", Day.AddDays(-1), 10m);
        return new Seeded(prefix, customerName, vendorName);
    }

    private static Task<int> InvoiceAsync(IDbTransaction tx, long customer, string no, string type, string status, DateOnly day, decimal total) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, due_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                          supply_amt, tot_base_amt, warehouse_id, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @day, @day, @total, @total, @type, @status, 'USD', 1, @total, @total,
                   (SELECT id FROM bc_warehouse WHERE is_default), id, 't', 't'
            FROM bc_business_place WHERE is_default
            """,
            new { no, customer, day, total, type, status }, tx);

    private static Task<int> GoodsReceiptAsync(IDbTransaction tx, long vendor, string no, DateOnly day, decimal total) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO mm_goods_receipt (gr_no, type, vendor_id, gr_dt, tot_gr_amt, warehouse_id, currency_code, exchange_rate,
                                          business_place_id, created_by, updated_by)
            SELECT @no, 'ITEM', @vendor, @day, @total, (SELECT id FROM bc_warehouse WHERE is_default), 'USD', 1, id, 't', 't'
            FROM bc_business_place WHERE is_default
            """,
            new { no, vendor, day, total }, tx);

    private static Task<int> PaymentAsync(IDbTransaction tx, long vendor, string no, DateOnly day, decimal amount) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO mm_ap_payment (cls_ap_no, vendor_id, pay_method, cls_dt, total_amt, pay_amt, currency_code, exchange_rate,
                                       business_place_id, created_by, updated_by)
            SELECT @no, @vendor, 'CHECK', @day, @amount + 5, @amount, 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
            """,
            new { no, vendor, day, amount }, tx);

    private static Task<int> ReceiptAsync(IDbTransaction tx, long customer, string no, DateOnly day, decimal amount) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_ar_receipt (cls_ar_no, customer_id, total_amt, cls_dt, pay_method, currency_code, exchange_rate, business_place_id,
                                       created_by, updated_by)
            SELECT @no, @customer, @amount, @day, 'CHECK', 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
            """,
            new { no, customer, day, amount }, tx);
}
