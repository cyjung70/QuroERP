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
/// Period sales reads on real PostgreSQL (SD-UC-019, TASK-SD-024). Each test writes its own customers with invoices and a Credit Memo
/// of 2031 in one transaction that is rolled back, then reads them with the repository and the rules the service uses. The base
/// currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class PeriodSalesRepositoryTests(AuthSchemaFixture db)
{
    private const int Year = 2031;
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);

    private IPeriodSalesRepository Repository => db.Get<IPeriodSalesRepository>();

    // Customer A (US, CA): an invoice of 15 January (rep KIM), 300 with an item line of class BOLT 200 and a line without item 100;
    // a Credit Memo of 3 March, −50 on BOLT; a void invoice; an invoice of the year before. Customer B (KR, no state): a KRW invoice
    // of 5 May, 10,000 at 0.00074 = 7.40, without lines.
    [DatabaseFact, Trait("Id", "SD-UT-951"), Trait("Id", "SD-UT-966"), Trait("Id", "SD-UT-981"), Trait("Rule", "SD-BR-951")]
    public async Task TheYearsDocuments_NotVoid_GiveTheRowsOfEachRowBasis()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var byClass = await RowsAsync(tx, data, PeriodSalesGrouping.Class);
        var byRegion = await RowsAsync(tx, data, PeriodSalesGrouping.Region);
        var byRep = await RowsAsync(tx, data, PeriodSalesGrouping.Rep);

        byClass.Select(r => (r.Key.Class, r.SalesAmt, r.CreditAmt)).Should().Equal((null, 107.40m, 0m), (data.Class, 200m, 50m));
        byRegion.Select(r => (r.Key.Country, r.Key.State, r.SalesAmt, r.CreditAmt)).Should().Equal(("KR", null, 7.40m, 0m), ("US", "CA", 300m, 50m));
        byRep.Select(r => (r.Key.Rep, r.NetAmt)).Should().Equal((null, -42.60m), ("KIM", 300m));
        byClass.Single(r => r.Key.Class == data.Class).MonthCredit[2].Should().Be(50m);
    }

    [DatabaseFact, Trait("Id", "SD-UT-951"), Trait("Rule", "SD-BR-951")]
    public async Task AnotherCompany_ReadsNoDocuments()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);
        var (from, to) = PeriodSalesReport.Period(Year);

        var other = await Repository.FindDocumentsAsync(from, to, db.Company.CompanyId + 1_000_000, tx, None);
        var lines = await Repository.FindLinesAsync(from, to, db.Company.CompanyId + 1_000_000, tx, None);

        other.Should().NotContain(d => d.CustomerId == data.A || d.CustomerId == data.B);
        lines.Should().BeEmpty();
    }

    private async Task<IReadOnlyList<PeriodSalesRow>> RowsAsync(IDbTransaction tx, Seeded data, PeriodSalesGrouping grouping)
    {
        var (from, to) = PeriodSalesReport.Period(Year);
        var documents = (await Repository.FindDocumentsAsync(from, to, db.Company.CompanyId, tx, None))
            .Where(d => d.CustomerId == data.A || d.CustomerId == data.B).ToList();
        var lines = await Repository.FindLinesAsync(from, to, db.Company.CompanyId, tx, None);
        return PeriodSalesReport.Summarize(grouping, documents, lines, "USD", Rounder);
    }

    private sealed record Seeded(long A, long B, string Class);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "PSR" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long A, long B, long Item, long Warehouse, long NoTax)>(
            """
            WITH a AS (INSERT INTO bc_customer (c_name, country, state, created_by, updated_by)
                       VALUES (@prefix || 'A', 'US', 'CA', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_customer (c_name, country, created_by, updated_by) VALUES (@prefix || 'B', 'KR', 't', 't') RETURNING id),
                 i AS (INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, created_by, updated_by)
                       VALUES (@prefix || 'I', 'Period sales item', 'INVENTORY', @prefix, 'Y', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b), (SELECT id FROM i),
                   (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE')
            """,
            new { prefix }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Warehouse", "@Item"), new { ids.Warehouse, ids.Item }, tx);

        var invoice = await InvoiceAsync(tx, ids.A, "IV", "OP", new(Year, 1, 15), 300m, "KIM");
        await LineAsync(tx, invoice, 1, ids.Item, 200m, ids.Warehouse, ids.NoTax);
        await LineAsync(tx, invoice, 2, null, 100m, ids.Warehouse, ids.NoTax);
        var memo = await InvoiceAsync(tx, ids.A, "CM", "OP", new(Year, 3, 3), -50m, null);
        await LineAsync(tx, memo, 1, ids.Item, -50m, ids.Warehouse, ids.NoTax);
        await InvoiceAsync(tx, ids.A, "IV", "VO", new(Year, 2, 1), 999m, "KIM");
        await InvoiceAsync(tx, ids.A, "IV", "OP", new(Year - 1, 12, 31), 77m, "KIM");
        await InvoiceAsync(tx, ids.B, "IV", "OP", new(Year, 5, 5), 10_000m, null, "KRW", 0.00074m);
        return new Seeded(ids.A, ids.B, prefix);
    }

    private static Task<long> InvoiceAsync(
        IDbTransaction tx, long customer, string type, string status, DateOnly dnDt, decimal total, string? rep, string currency = "USD",
        decimal rate = 1m) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, tot_dn_amt, bal_amt, type, status, rep, currency_code, exchange_rate,
                                          supply_amt, tot_base_amt, warehouse_id, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @dnDt, @total, @total, @type, @status, @rep, @currency, @rate, @total, @total * @rate,
                   (SELECT id FROM bc_warehouse WHERE is_default), id, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { no = "DN" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), customer, dnDt, total, type, status, rep, currency, rate },
            tx);

    private static Task<int> LineAsync(IDbTransaction tx, long invoice, int seq, long? item, decimal amount, long warehouse, long noTax) =>
        tx.Connection!.ExecuteAsync(
            $"""
            INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, item_name, dn_qty, dn_prc, dn_amt, supply_amt, warehouse_id,
                                               location_id, lot_id, tax_code_id, created_by, updated_by)
            VALUES (@invoice, @seq, @item, 'Line', 1, @amount, @amount, @amount, @warehouse, {StarKeys.Location("@warehouse")},
                    CASE WHEN @item::bigint IS NULL THEN NULL ELSE {StarKeys.Lot("@item")} END, @noTax, 't', 't')
            """,
            new { invoice, seq, item, amount, warehouse, noTax },
            tx);
}
