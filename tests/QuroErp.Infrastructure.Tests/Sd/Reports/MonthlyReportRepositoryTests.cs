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
/// Monthly report reads on real PostgreSQL (SD-UC-043, TASK-SD-052). Each test reads the period, writes its own invoices, Credit Memo
/// with an applied line, goods receipts, payment, receipt and monthly inventory rows (some outside the period or void) in one
/// transaction that is rolled back, reads again and checks only what its own rows added, so other data of the period does not matter.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class MonthlyReportRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly From = new(2041, 1, 1);
    private static readonly DateOnly To = new(2041, 3, 17);

    private IMonthlyReportRepository Repository => db.Get<IMonthlyReportRepository>();

    [DatabaseFact, Trait("Id", "SD-UT-811"), Trait("Id", "SD-UC-043-T01"), Trait("Rule", "SD-BR-811")]
    public async Task TheFlowsOfThePeriod_AreReadByTheirDate_WithoutVoidDocuments()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var before = await Repository.FindFlowsAsync(From, To, db.Company.CompanyId, tx, None);
        await SeedAsync(tx);

        var after = await Repository.FindFlowsAsync(From, To, db.Company.CompanyId, tx, None);

        var added = after.Except(before).OrderBy(f => f.Item).ThenBy(f => f.Dt).ThenBy(f => f.Amount)
            .Select(f => (f.Item, f.Dt, f.Amount, f.TotAmt, f.TotBaseAmt, f.ExchangeRate)).ToList();
        added.Should().Equal(
            (MonthlyItem.Invoice, new DateOnly(2041, 1, 10), 500m, 500m, 500m, 1m),
            (MonthlyItem.Invoice, new DateOnly(2041, 3, 2), 1_350_000m, 1_350_000m, 999m, 0.00074m),
            (MonthlyItem.CreditMemo, new DateOnly(2041, 2, 5), -30m, -30m, -30m, 1m),
            (MonthlyItem.AppliedCredit, new DateOnly(2041, 3, 1), 20m, -30m, -30m, 1m),
            (MonthlyItem.GoodsReceipt, new DateOnly(2041, 2, 8), 450m, 450m, 450m, 1m),
            (MonthlyItem.Payment, new DateOnly(2041, 2, 20), 280m, 0m, 0m, 1m),
            (MonthlyItem.Receipt, new DateOnly(2041, 3, 10), 150m, 0m, 0m, 1m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-811"), Trait("Id", "SD-UC-043-T04"), Trait("Rule", "SD-BR-811")]
    public async Task TheInventory_IsTheSumOfEachMonthsRows()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var before = Sums(await Repository.FindInventoryAsync("204101", "204103", db.Company.CompanyId, tx, None));
        await SeedAsync(tx);

        var after = Sums(await Repository.FindInventoryAsync("204101", "204103", db.Company.CompanyId, tx, None));

        foreach (var (month, added) in new[] { ("204101", 1_000m), ("204102", 1_150.5m), ("204103", 0m) })
        {
            (after.GetValueOrDefault(month) - before.GetValueOrDefault(month)).Should().Be(added, month);
        }
    }

    [DatabaseFact, Trait("Id", "SD-UT-811"), Trait("Rule", "SD-BR-811")]
    public async Task AnotherCompany_ReadsNothing()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        await SeedAsync(tx);

        var other = db.Company.CompanyId + 1_000_000;
        (await Repository.FindFlowsAsync(From, To, other, tx, None)).Should().BeEmpty();
        (await Repository.FindInventoryAsync("204101", "204103", other, tx, None)).Should().BeEmpty();
    }

    private static Dictionary<string, decimal> Sums(IEnumerable<MonthlyInventory> rows) =>
        rows.GroupBy(r => r.YearMonth).ToDictionary(g => g.Key, g => g.Sum(r => r.BalAmt), StringComparer.Ordinal);

    private static async Task SeedAsync(IDbTransaction tx)
    {
        var prefix = "MR" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var customer = await tx.Connection!.QuerySingleAsync<long>(
            "INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@name, 't', 't') RETURNING id", new { name = prefix + "C" }, tx);
        var vendor = await tx.Connection!.QuerySingleAsync<long>(
            "INSERT INTO bc_vendor (v_name, currency_code, created_by, updated_by) VALUES (@name, 'USD', 't', 't') RETURNING id",
            new { name = prefix + "V" }, tx);
        var item = await tx.Connection!.QuerySingleAsync<long>(
            "INSERT INTO bc_item (item_cd, created_by, updated_by) VALUES (@code, 't', 't') RETURNING id", new { code = prefix + "I" }, tx);

        await InvoiceAsync(tx, customer, prefix + "IV", "IV", "OP", new(2041, 1, 10), 500m, 500m, 1m);
        await InvoiceAsync(tx, customer, prefix + "KR", "IV", "OP", new(2041, 3, 2), 1_350_000m, 999m, 0.00074m);
        var memo = await InvoiceAsync(tx, customer, prefix + "CM", "CM", "OP", new(2041, 2, 5), -30m, -30m, 1m);
        await InvoiceAsync(tx, customer, prefix + "VO", "IV", "VO", new(2041, 2, 6), 90m, 90m, 1m);
        await InvoiceAsync(tx, customer, prefix + "IV9", "IV", "OP", new(2041, 3, 18), 70m, 70m, 1m);
        await tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_cm_clear (credit_memo_id, cls_dt, cls_amt, credit_amt, created_by, updated_by)
            VALUES (@memo, '2041-03-01', 20, 20, 't', 't')
            """, new { memo }, tx);
        await GoodsReceiptAsync(tx, vendor, prefix + "GR", new(2041, 2, 8), 450m);
        await GoodsReceiptAsync(tx, vendor, prefix + "GRV", new(2041, 2, 9), 0m);
        await GoodsReceiptAsync(tx, vendor, prefix + "GR0", new(2040, 12, 31), 40m);
        await tx.Connection!.ExecuteAsync(
            """
            INSERT INTO mm_ap_payment (cls_ap_no, vendor_id, pay_method, cls_dt, total_amt, pay_amt, currency_code, exchange_rate,
                                       business_place_id, created_by, updated_by)
            SELECT @no, @vendor, 'CHECK', '2041-02-20', 285, 280, 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
            """, new { no = prefix + "PY", vendor }, tx);
        await tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_ar_receipt (cls_ar_no, customer_id, total_amt, cls_dt, pay_method, currency_code, exchange_rate, business_place_id,
                                       created_by, updated_by)
            SELECT @no, @customer, 150, '2041-03-10', 'CHECK', 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
            """, new { no = prefix + "CR", customer }, tx);
        await tx.Connection!.ExecuteAsync(
            """
            INSERT INTO mm_monthly_inventory (year_month, item_id, warehouse_id, bal_qty, bal_amt, created_by, updated_by)
            SELECT m.year_month, @item, w.id, 1, m.bal_amt, 't', 't'
            FROM (VALUES ('204101', 1000::numeric), ('204102', 1150.5::numeric), ('204012', 77::numeric)) AS m (year_month, bal_amt)
            CROSS JOIN (SELECT id FROM bc_warehouse WHERE is_default) w
            """, new { item }, tx);
    }

    private static Task<long> InvoiceAsync(
        IDbTransaction tx, long customer, string no, string type, string status, DateOnly day, decimal total, decimal totalBase, decimal rate) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, due_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                          supply_amt, tot_base_amt, warehouse_id, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @day, @day, @total, @total, @type, @status, 'USD', @rate, @total, @totalBase,
                   (SELECT id FROM bc_warehouse WHERE is_default), id, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { no, customer, day, total, totalBase, rate, type, status }, tx);

    private static Task<int> GoodsReceiptAsync(IDbTransaction tx, long vendor, string no, DateOnly day, decimal total) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO mm_goods_receipt (gr_no, type, vendor_id, gr_dt, tot_gr_amt, tot_base_amt, warehouse_id, currency_code, exchange_rate,
                                          business_place_id, created_by, updated_by)
            SELECT @no, 'ITEM', @vendor, @day, @total, @total, (SELECT id FROM bc_warehouse WHERE is_default), 'USD', 1, id, 't', 't'
            FROM bc_business_place WHERE is_default
            """,
            new { no, vendor, day, total }, tx);
}
