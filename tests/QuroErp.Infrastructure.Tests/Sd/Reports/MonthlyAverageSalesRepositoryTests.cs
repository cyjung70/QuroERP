using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.Reports;

/// <summary>
/// Monthly average sales reads on real PostgreSQL (SD-UC-023, SD-UC-024, TASK-SD-028). Each test writes its own items under a new
/// item class, with invoices and a Credit Memo, in one transaction that is rolled back, then reads them with the repository and the
/// rules the service uses. The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class MonthlyAverageSalesRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly ReportDt = new(2026, 12, 9);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);

    private IMonthlyAverageSalesRepository Repository => db.Get<IMonthlyAverageSalesRepository>();

    // Class X: BOLT 2 × 10 today, 3 × 10 twenty days ago, a Credit Memo of −1 × 10 five days ago, a void invoice of 50 today, 7 × 10
    // a day before the last 365 days; NUT 1 × 10,000 KRW at 0.00074 ten days ago. Class Y: one invoice of 4 × 5 today.
    [DatabaseFact, Trait("Id", "SD-UT-967"), Trait("Id", "SD-UT-951"), Trait("Id", "SD-UT-981"), Trait("Rule", "SD-BR-951")]
    public async Task Summary_CountsInvoicesAndCreditMemosOfThePeriod_NotVoid_InTheBaseCurrency()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = await BuildAsync(tx, null, detail: false);
        var mine = rows.Where(r => r.ItemClass == data.X || r.ItemClass == data.Y).ToList();

        // X: 2 + 3 − 1 + 1 qty; 20 + 30 − 10 + 7.40 amount, all in the last 14 days but the 3 × 10 of twenty days ago
        mine.Select(r => (r.ItemClass, r.ThisYearQty, r.ThisYearAmt, r.Qty14, r.Amt14, r.Qty30, r.Amt365))
            .Should().Equal((data.X, 5m, 47.4m, 2m, 17.4m, 5m, 47.4m), (data.Y, 4m, 20m, 4m, 20m, 4m, 20m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-968"), Trait("Rule", "SD-BR-968")]
    public async Task Detail_ReadsOnlyTheItemsOfTheClass()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = await BuildAsync(tx, data.X, detail: true);

        rows.Select(r => (r.ItemCd, r.ItemName, r.ThisYearQty, r.ThisYearAmt))
            .Should().Equal((data.X + "BOLT", "Bolt", 4m, 40m), (data.X + "NUT", "Nut", 1m, 7.4m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-967"), Trait("Rule", "SD-BR-967")]
    public async Task FirstInvoiceDate_LeavesOutVoidInvoicesAndCreditMemos_AndTheCompanyLimitsTheLines()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);
        var early = new DateOnly(1990, 1, 1);
        await InvoiceAsync(tx, data, "IV", "VO", early, (data.Bolt, 1m, 1m));
        await InvoiceAsync(tx, data, "CM", "OP", early, (data.Bolt, -1m, 1m));
        await InvoiceAsync(tx, data, "IV", "OP", early.AddDays(1), (data.Bolt, 1m, 1m));

        (await Repository.FindFirstInvoiceDateAsync(early, db.Company.CompanyId, tx, None)).Should().BeNull();
        (await Repository.FindFirstInvoiceDateAsync(early.AddDays(5), db.Company.CompanyId, tx, None)).Should().Be(early.AddDays(1));
        (await Repository.FindLinesAsync(early, ReportDt, data.X, db.Company.CompanyId + 1_000_000, tx, None)).Should().BeEmpty();
    }

    private async Task<IReadOnlyList<MonthlyAverageSalesRow>> BuildAsync(IDbTransaction tx, string? itemClass, bool detail)
    {
        var (from, to) = MonthlyAverageSalesReport.Period(ReportDt);
        return MonthlyAverageSalesReport.Build(
            await Repository.FindLinesAsync(from, to, itemClass, db.Company.CompanyId, tx, None), ReportDt,
            await Repository.FindFirstInvoiceDateAsync(to, db.Company.CompanyId, tx, None), detail, "USD", Rounder, 2);
    }

    private sealed record Seeded(string X, string Y, long Bolt, long Nut, long Apple, long Customer, long Warehouse, long NoTax);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var x = "MX" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var y = "MY" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long Bolt, long Nut, long Apple, long Customer, long Warehouse, long NoTax)>(
            """
            WITH b AS (INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, created_by, updated_by)
                       VALUES (@x || 'BOLT', 'Bolt', 'INVENTORY', @x, 'Y', 't', 't') RETURNING id),
                 n AS (INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, created_by, updated_by)
                       VALUES (@x || 'NUT', 'Nut', 'SERVICE', @x, 'Y', 't', 't') RETURNING id),
                 a AS (INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, created_by, updated_by)
                       VALUES (@y || 'APPLE', 'Apple', 'INVENTORY', @y, 'Y', 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@x, 't', 't') RETURNING id)
            SELECT (SELECT id FROM b), (SELECT id FROM n), (SELECT id FROM a), (SELECT id FROM c),
                   (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE')
            """,
            new { x, y }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Warehouse", "@Bolt"), new { ids.Warehouse, ids.Bolt }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Warehouse", "@Nut"), new { ids.Warehouse, ids.Nut }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Warehouse", "@Apple"), new { ids.Warehouse, ids.Apple }, tx);
        var data = new Seeded(x, y, ids.Bolt, ids.Nut, ids.Apple, ids.Customer, ids.Warehouse, ids.NoTax);

        await InvoiceAsync(tx, data, "IV", "OP", ReportDt, (data.Bolt, 2m, 10m));
        await InvoiceAsync(tx, data, "IV", "OP", ReportDt.AddDays(-20), (data.Bolt, 3m, 10m));
        await InvoiceAsync(tx, data, "CM", "OP", ReportDt.AddDays(-5), (data.Bolt, -1m, 10m));
        await InvoiceAsync(tx, data, "IV", "VO", ReportDt, (data.Bolt, 5m, 10m));
        await InvoiceAsync(tx, data, "IV", "OP", ReportDt.AddDays(-365), (data.Bolt, 7m, 10m));
        await InvoiceAsync(tx, data, "IV", "OP", ReportDt.AddDays(-10), "KRW", 0.00074m, (data.Nut, 1m, 10_000m));
        await InvoiceAsync(tx, data, "IV", "OP", ReportDt, (data.Apple, 4m, 5m));
        return data;
    }

    private static Task InvoiceAsync(
        IDbTransaction tx, Seeded data, string type, string status, DateOnly dnDt, params (long Item, decimal Qty, decimal Prc)[] lines) =>
        InvoiceAsync(tx, data, type, status, dnDt, "USD", 1m, lines);

    // One invoice or Credit Memo; each line's amount and supply amount are qty × price (a Credit Memo's qty is negative)
    private static async Task InvoiceAsync(
        IDbTransaction tx, Seeded data, string type, string status, DateOnly dnDt, string currency, decimal rate,
        params (long Item, decimal Qty, decimal Prc)[] lines)
    {
        var total = lines.Sum(l => l.Qty * l.Prc);
        var id = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                          warehouse_id, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @dnDt, @total, @total, @type, @status, @currency, @rate, @warehouse, id, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new
            {
                no = "DN" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                customer = data.Customer,
                dnDt,
                total,
                type,
                status,
                currency,
                rate,
                warehouse = data.Warehouse,
            },
            tx);
        for (var i = 0; i < lines.Length; i++)
        {
            var (item, qty, prc) = lines[i];
            await tx.Connection!.ExecuteAsync(
                $"""
                INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, dn_qty, dn_prc, dn_amt, supply_amt, warehouse_id, location_id,
                                                   lot_id, tax_code_id, created_by, updated_by)
                VALUES (@id, @seq, @item, @qty, @prc, @amount, @amount, @warehouse, {StarKeys.Location("@warehouse")}, {StarKeys.Lot("@item")},
                        @noTax, 't', 't')
                """,
                new { id, seq = i + 1, item, qty, prc, amount = qty * prc, warehouse = data.Warehouse, noTax = data.NoTax },
                tx);
        }
    }
}
