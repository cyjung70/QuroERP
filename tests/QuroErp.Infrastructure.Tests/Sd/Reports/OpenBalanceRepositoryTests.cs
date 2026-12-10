using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.Reports;

/// <summary>
/// Open balance reads on real PostgreSQL (SD-UC-041, TASK-SD-050). Each test writes its own customer with invoices, a Credit Memo,
/// receipts and a Credit Memo application in one transaction that is rolled back, then reads them with the repository and the rules
/// the service uses. The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class OpenBalanceRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Today = new(2026, 12, 5);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);

    private IOpenBalanceRepository Repository => db.Get<IOpenBalanceRepository>();

    [DatabaseFact, Trait("Id", "SD-UT-809"), Trait("Id", "SD-UC-041-T01"), Trait("Id", "SD-UC-041-T02"), Trait("Rule", "SD-BR-809")]
    public async Task Report_LeavesOutVoidAndClosedDocuments_AndSumsTheReceiptsDiscountsAndCredits()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var result = await ReportAsync(tx, new(data.A, null));

        // Invoice 1: 500 − (150 + 10) − 100 = 240; invoice 2: 200 − 60 credit = 140; Credit Memo −100 + 60 = −40; KRW 10,000
        result.Rows.Select(r => (r.CurrencyCode, r.DocumentId, r.Amounts)).Should().Equal(
            ("KRW", data.Krw, new OpenBalanceAmounts(10_000m, 0m, 0m, 0m, 10_000m)),
            ("USD", data.Paid, new OpenBalanceAmounts(500m, 250m, 10m, 0m, 240m)),
            ("USD", data.Memo, new OpenBalanceAmounts(-100m, 0m, 0m, -60m, -40m)),
            ("USD", data.Credited, new OpenBalanceAmounts(200m, 0m, 0m, 60m, 140m)));
        result.BaseTotal.BalAmt.Should().Be(347.4m);
    }

    [DatabaseFact, Trait("Id", "SD-UT-809"), Trait("Id", "SD-UC-041-T03"), Trait("Rule", "SD-BR-809"), Trait("Rule", "SD-BR-308")]
    public async Task TheBalanceTotal_IsTheCustomerScreensBalance()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var usd = await ReportAsync(tx, new(data.A, "USD"));
        var customer = await db.Get<ICustomerRepository>().FindAsync(data.A, forUpdate: false, db.Company.CompanyId, tx, None);
        var all = await ReportAsync(tx, new(data.A, null));

        usd.Rows.Should().OnlyContain(r => r.CurrencyCode == "USD").And.HaveCount(3);
        all.CurrencyTotals.Sum(t => t.Amounts.BalAmt).Should().Be(customer!.BalAmt);
    }

    [DatabaseFact, Trait("Id", "SD-UT-809"), Trait("Rule", "SD-BR-809")]
    public async Task AnotherCompany_ReadsNoDocumentAndNoCustomer()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);
        var other = db.Company.CompanyId + 1_000_000;

        (await Repository.FindDocumentsAsync(new(data.A, null), other, tx, None)).Should().BeEmpty();
        (await Repository.FindClearingsAsync(new(data.A, null), other, tx, None)).Should().BeEmpty();
        (await Repository.FindCustomerNameAsync(data.A, other, tx, None)).Should().BeNull();
        (await Repository.FindCustomerNameAsync(data.A, db.Company.CompanyId, tx, None)).Should().Be(data.Name);
    }

    private async Task<OpenBalanceResult> ReportAsync(IDbTransaction tx, OpenBalanceFilter filter) =>
        OpenBalanceReport.Build(
            await Repository.FindDocumentsAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindClearingsAsync(filter, db.Company.CompanyId, tx, None), "USD", Rounder);

    private sealed record Seeded(string Name, long A, long Paid, long Credited, long Memo, long Krw);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var name = "OPB" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var a = await tx.Connection!.QuerySingleAsync<long>(
            "INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@name, 't', 't') RETURNING id", new { name }, tx);

        // bal_amt is the current balance after every line below (SD-BR-253, SD-BR-261)
        var paid = await InvoiceAsync(tx, a, "IV", "PA", Today.AddDays(-40), 500m, 240m);
        var credited = await InvoiceAsync(tx, a, "IV", "PA", Today.AddDays(-5), 200m, 140m);
        var memo = await InvoiceAsync(tx, a, "CM", "PA", Today.AddDays(-10), -100m, -40m);
        var closed = await InvoiceAsync(tx, a, "IV", "CL", Today.AddDays(-20), 80m, 0m);
        await InvoiceAsync(tx, a, "IV", "VO", Today.AddDays(-3), 90m, 90m);
        var krw = await InvoiceAsync(tx, a, "IV", "OP", Today.AddDays(-2), 10_000m, 10_000m, "KRW", 0.00074m, 7.4m);

        await ReceiptAsync(tx, a, paid, 150m, 10m);
        await ReceiptAsync(tx, a, paid, 100m, 0m);
        await ReceiptAsync(tx, a, closed, 80m, 0m);
        await tx.Connection!.ExecuteAsync(
            """
            WITH x AS (INSERT INTO sd_cm_apply (sales_invoice_id, total_amt, cls_dt, apply_flag, created_by, updated_by)
                       VALUES (@credited, 60, @today, 'Y', 't', 't') RETURNING id)
            INSERT INTO sd_cm_clear (cm_apply_id, credit_memo_id, cls_dt, cls_amt, credit_amt, created_by, updated_by)
            SELECT id, @memo, @today, 60, 100, 't', 't' FROM x
            """,
            new { credited, memo, today = Today }, tx);
        return new Seeded(name, a, paid, credited, memo, krw);
    }

    // A receipt of one line on the invoice (one line per invoice and receipt)
    private static async Task ReceiptAsync(IDbTransaction tx, long customer, long invoice, decimal amount, decimal discount)
    {
        var receipt = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_ar_receipt (cls_ar_no, customer_id, total_amt, cls_dt, pay_method, currency_code, exchange_rate, business_place_id,
                                       created_by, updated_by)
            SELECT @no, @customer, @amount, @today, 'CHECK', 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default RETURNING id
            """,
            new { no = "CR" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), customer, amount, today = Today }, tx);
        await tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_ar_clear (ar_receipt_id, seq, sales_invoice_id, cls_dt, cls_amt, dc_amt, created_by, updated_by)
            VALUES (@receipt, 1, @invoice, @today, @amount, @discount, 't', 't')
            """,
            new { receipt, invoice, today = Today, amount, discount }, tx);
    }

    private static Task<long> InvoiceAsync(
        IDbTransaction tx, long customer, string type, string status, DateOnly dnDt, decimal total, decimal balance,
        string currency = "USD", decimal rate = 1m, decimal? baseTotal = null) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, due_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                          supply_amt, tot_base_amt, warehouse_id, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @dnDt, @dnDt, @total, @balance, @type, @status, @currency, @rate, @total, @baseTotal,
                   (SELECT id FROM bc_warehouse WHERE is_default), id, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new
            {
                no = "DN" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                customer,
                dnDt,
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
