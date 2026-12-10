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
/// AR aging reads on real PostgreSQL (SD-UC-032, SD-UC-033, TASK-SD-041). Each test writes its own customers with invoices, a
/// Credit Memo, a receipt and a Credit Memo application in one transaction that is rolled back, then reads them with the repository
/// and the rules the service uses. The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class ArAgingRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly AsOf = new(2026, 12, 5);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);

    private IArAgingRepository Repository => db.Get<IArAgingRepository>();

    // Customer A: invoice 1 (500, due 30 days ago) paid 150 + 10 discount on the as-of date and 100 the day after; invoice 2 (200)
    // with 60 of the Credit Memo (−100) applied on the as-of date; a void invoice; an invoice dated after the as-of date; a KRW
    // invoice. Customer B: one invoice of 30.
    [DatabaseFact, Trait("Id", "SD-UT-801"), Trait("Id", "SD-UT-803"), Trait("Id", "SD-UC-032-T03"), Trait("Rule", "SD-BR-801")]
    public async Task Summary_CountsTheClearingByItsLineDate_AndLeavesOutVoidAndLaterDocuments()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var result = await SummaryAsync(tx, new(AsOf, null, null));
        var mine = result.Rows.Where(r => r.CustomerId == data.A || r.CustomerId == data.B).ToList();

        // USD A: 500 − 160 = 340 in 1–30 (due 30 days ago); 200 − 60 = 140 Current; Credit Memo −100 + 60 = −40 aged 10 days
        mine.Select(r => (r.CurrencyCode, r.CustomerId, r.Amounts.BalAmt, r.Amounts.CurAmt, r.Amounts.OneAmt)).Should().Equal(
            ("KRW", data.A, 10_000m, 10_000m, 0m),
            ("USD", data.A, 440m, 140m, 300m),
            ("USD", data.B, 30m, 30m, 0m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-801"), Trait("Id", "SD-UC-032-T04"), Trait("Id", "SD-UC-033-T03"), Trait("Rule", "SD-BR-801")]
    public async Task AFutureAsOfDate_GivesTheCurrentBalances()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);
        var later = AsOf.AddDays(400);

        var filter = new ArAgingFilter(later, "USD", data.A);
        var detail = ArAgingReport.Detail(
            await Repository.FindDocumentsAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindClearingsAsync(filter, db.Company.CompanyId, tx, None), later, 30, "USD", Rounder);
        var stored = (await tx.Connection!.QueryAsync<(string DnNo, decimal BalAmt)>(
            "SELECT dn_no, bal_amt FROM sd_sales_invoice WHERE customer_id = @A AND currency_code = 'USD' AND status <> 'VO' AND bal_amt <> 0",
            new { data.A }, tx)).ToDictionary(r => r.DnNo, r => r.BalAmt);

        detail.Rows.ToDictionary(r => r.DnNo, r => r.Amounts.BalAmt).Should().BeEquivalentTo(stored);
    }

    [DatabaseFact, Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public async Task TheCurrency_TheCustomer_AndTheCompany_LimitTheDocuments()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var krw = await Repository.FindDocumentsAsync(new(AsOf, "KRW", data.A), db.Company.CompanyId, tx, None);
        var b = await Repository.FindDocumentsAsync(new(AsOf, null, data.B), db.Company.CompanyId, tx, None);
        var other = await Repository.FindDocumentsAsync(new(AsOf, null, data.A), db.Company.CompanyId + 1_000_000, tx, None);

        krw.Should().ContainSingle().Which.Should().Match<ArAgingDocument>(d => d.TotAmt == 10_000m && d.TotBaseAmt == 7.4m);
        b.Select(d => d.TotAmt).Should().Equal(30m);
        other.Should().BeEmpty();
        (await Repository.FindCustomerNameAsync(data.A, db.Company.CompanyId, tx, None)).Should().Be(data.Prefix + "A");
    }

    private async Task<ArAgingResult<ArAgingCustomer>> SummaryAsync(IDbTransaction tx, ArAgingFilter filter) =>
        ArAgingReport.Summarize(
            await Repository.FindDocumentsAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindClearingsAsync(filter, db.Company.CompanyId, tx, None), filter.AsOf, 30, "USD", Rounder);

    private sealed record Seeded(string Prefix, long A, long B);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "ARA" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long A, long B)>(
            """
            WITH a AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'A', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'B', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b)
            """,
            new { prefix }, tx);
        var (a, b) = ids;

        // bal_amt is the current balance after every line below (SD-BR-253, SD-BR-261)
        var paid = await InvoiceAsync(tx, a, "IV", "OP", AsOf.AddDays(-40), AsOf.AddDays(-30), 500m, 240m);
        var credited = await InvoiceAsync(tx, a, "IV", "OP", AsOf.AddDays(-5), AsOf.AddDays(25), 200m, 140m);
        var memo = await InvoiceAsync(tx, a, "CM", "OP", AsOf.AddDays(-10), AsOf.AddDays(-10), -100m, -40m);
        await InvoiceAsync(tx, a, "IV", "VO", AsOf.AddDays(-3), AsOf.AddDays(-3), 0m, 0m);
        await InvoiceAsync(tx, a, "IV", "OP", AsOf.AddDays(1), AsOf.AddDays(31), 70m, 70m);
        await InvoiceAsync(tx, a, "IV", "OP", AsOf.AddDays(-2), AsOf.AddDays(28), 10_000m, 10_000m, "KRW", 0.00074m, 7.4m);
        await InvoiceAsync(tx, b, "IV", "OP", AsOf.AddDays(-1), AsOf.AddDays(29), 30m, 30m);

        await ReceiptAsync(tx, a, paid, AsOf, 150m, 10m);
        await ReceiptAsync(tx, a, paid, AsOf.AddDays(1), 100m, 0m);
        await tx.Connection!.ExecuteAsync(
            """
            WITH x AS (INSERT INTO sd_cm_apply (sales_invoice_id, total_amt, cls_dt, apply_flag, created_by, updated_by)
                       VALUES (@credited, 60, @asOf, 'Y', 't', 't') RETURNING id)
            INSERT INTO sd_cm_clear (cm_apply_id, credit_memo_id, cls_dt, cls_amt, credit_amt, created_by, updated_by)
            SELECT id, @memo, @asOf, 60, 100, 't', 't' FROM x
            """,
            new { credited, memo, asOf = AsOf }, tx);
        return new Seeded(prefix, a, b);
    }

    // A receipt of one line on the invoice (one line per invoice and receipt)
    private static async Task ReceiptAsync(IDbTransaction tx, long customer, long invoice, DateOnly clsDt, decimal amount, decimal discount)
    {
        var receipt = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_ar_receipt (cls_ar_no, customer_id, total_amt, cls_dt, pay_method, currency_code, exchange_rate, business_place_id,
                                       created_by, updated_by)
            SELECT @no, @customer, @amount, @clsDt, 'CHECK', 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default RETURNING id
            """,
            new { no = "CR" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), customer, amount, clsDt }, tx);
        await tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_ar_clear (ar_receipt_id, seq, sales_invoice_id, cls_dt, cls_amt, dc_amt, created_by, updated_by)
            VALUES (@receipt, 1, @invoice, @clsDt, @amount, @discount, 't', 't')
            """,
            new { receipt, invoice, clsDt, amount, discount }, tx);
    }

    private static Task<long> InvoiceAsync(
        IDbTransaction tx, long customer, string type, string status, DateOnly dnDt, DateOnly dueDt, decimal total, decimal balance,
        string currency = "USD", decimal rate = 1m, decimal? baseTotal = null) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, due_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                          supply_amt, tot_base_amt, warehouse_id, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @dnDt, @dueDt, @total, @balance, @type, @status, @currency, @rate, @total, @baseTotal,
                   (SELECT id FROM bc_warehouse WHERE is_default), id, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new
            {
                no = "DN" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                customer,
                dnDt,
                dueDt,
                total,
                balance,
                type,
                status,
                currency,
                rate,
                baseTotal = baseTotal ?? total,
            },
            tx);
}
