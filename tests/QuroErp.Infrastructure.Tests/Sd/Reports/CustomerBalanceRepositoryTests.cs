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
/// Customer balance reads on real PostgreSQL (SD-UC-035, SD-UC-036, TASK-SD-044). Each test writes its own customers with invoices,
/// a Credit Memo, receipts and a Credit Memo application in one transaction that is rolled back, then reads them with the repository
/// and the rules the service uses. The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class CustomerBalanceRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly AsOf = new(2026, 12, 5);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);

    private ICustomerBalanceRepository Repository => db.Get<ICustomerBalanceRepository>();

    // Customer A: invoice 1 (500) paid 150 + 10 discount on the as-of date and 100 the day after; invoice 2 (200) with 60 of the
    // Credit Memo (−100) applied on the as-of date; a void invoice; an invoice dated after the as-of date. Customer B: an invoice of
    // 30 fully paid on the as-of date. Customer C: an invoice of 70 in KRW.
    [DatabaseFact, Trait("Id", "SD-UT-801"), Trait("Id", "SD-UT-805"), Trait("Id", "SD-UC-035-T01"), Trait("Rule", "SD-BR-805")]
    public async Task Summary_LeavesOutA0Balance_VoidAndLaterDocuments_AndTheNameMatchesFromItsStart()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var filter = new CustomerBalanceFilter(AsOf, data.Prefix, null, null);
        var result = CustomerBalanceReport.Summarize(
            await Repository.FindDocumentsAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindClearingsAsync(filter, db.Company.CompanyId, tx, None), AsOf, 200, "USD", Rounder);

        result.Rows.Select(r => (r.CurrencyCode, r.CustomerName, r.Amounts.BalAmt)).Should().Equal(
            ("KRW", data.Prefix + "C", 70m), ("USD", data.Prefix + "A", 440m));
        (await Repository.FindDocumentsAsync(new(AsOf, "X" + data.Prefix, null, null), db.Company.CompanyId, tx, None))
            .Should().BeEmpty("the name matches from its start");
    }

    [DatabaseFact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UC-036-T01"), Trait("Id", "SD-UC-036-T02"), Trait("Rule", "SD-BR-805")]
    public async Task Detail_OfThePickedCustomers_ShowsReceiptDiscountAndCredit_AndADocumentPaidLater()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var filter = new CustomerBalanceFilter(AsOf, null, "USD", [data.A]);
        var detail = CustomerBalanceReport.Detail(
            await Repository.FindDocumentsAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindClearingsAsync(filter, db.Company.CompanyId, tx, None), AsOf, "USD", Rounder);

        detail.Rows.Select(r => (r.Type, r.Amounts.TotAmt, r.Amounts.RcptAmt, r.Amounts.DcAmt, r.Amounts.CreditAmt, r.Amounts.BalAmt, r.CumAmt))
            .Should().Equal(
                ("IV", 500m, 150m, 10m, 0m, 340m, 340m),
                ("IV", 200m, 0m, 0m, 60m, 140m, 480m),
                ("CM", -100m, 0m, 0m, -60m, -40m, 440m));
        (await Repository.FindCustomerNamesAsync([data.C, data.A, data.B], db.Company.CompanyId, tx, None))
            .Should().Equal(data.Prefix + "A", data.Prefix + "B", data.Prefix + "C");
    }

    [DatabaseFact, Trait("Id", "SD-UT-801"), Trait("Id", "SD-UC-035-T03"), Trait("Id", "SD-UC-036-T03"), Trait("Rule", "SD-BR-801")]
    public async Task AFutureAsOfDate_GivesTheCurrentBalances()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);
        var later = AsOf.AddDays(400);

        var filter = new CustomerBalanceFilter(later, null, null, [data.A, data.B, data.C]);
        var detail = CustomerBalanceReport.Detail(
            await Repository.FindDocumentsAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindClearingsAsync(filter, db.Company.CompanyId, tx, None), later, "USD", Rounder);
        var stored = (await tx.Connection!.QueryAsync<(string DnNo, decimal BalAmt)>(
            """
            SELECT dn_no, bal_amt FROM sd_sales_invoice
            WHERE customer_id = ANY(@Ids) AND status <> 'VO' AND bal_amt <> 0
            """,
            new { Ids = new[] { data.A, data.B, data.C } }, tx)).ToDictionary(r => r.DnNo, r => r.BalAmt);

        detail.Rows.ToDictionary(r => r.DnNo, r => r.Amounts.BalAmt).Should().BeEquivalentTo(stored);
    }

    [DatabaseFact, Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public async Task TheCurrency_TheCustomers_AndTheCompany_LimitTheDocuments()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var krw = await Repository.FindDocumentsAsync(new(AsOf, data.Prefix, "KRW", null), db.Company.CompanyId, tx, None);
        var b = await Repository.FindDocumentsAsync(new(AsOf, null, null, [data.B]), db.Company.CompanyId, tx, None);
        var other = await Repository.FindDocumentsAsync(new(AsOf, data.Prefix, null, null), db.Company.CompanyId + 1_000_000, tx, None);

        krw.Should().ContainSingle().Which.Should().Match<ArAgingDocument>(d => d.TotAmt == 70m && d.CustomerId == data.C);
        b.Select(d => d.TotAmt).Should().Equal(30m);
        other.Should().BeEmpty();
        (await Repository.FindCustomerNamesAsync([data.A], db.Company.CompanyId + 1_000_000, tx, None)).Should().BeEmpty();
    }

    private sealed record Seeded(string Prefix, long A, long B, long C);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "CBL" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long A, long B, long C)>(
            """
            WITH a AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'A', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'B', 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'C', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b), (SELECT id FROM c)
            """,
            new { prefix }, tx);
        var (a, b, c) = ids;

        // bal_amt is the current balance after every line below (SD-BR-253, SD-BR-261)
        var paid = await InvoiceAsync(tx, a, "IV", "OP", AsOf.AddDays(-40), 500m, 240m);
        var credited = await InvoiceAsync(tx, a, "IV", "OP", AsOf.AddDays(-5), 200m, 140m);
        var memo = await InvoiceAsync(tx, a, "CM", "OP", AsOf.AddDays(-3), -100m, -40m);
        await InvoiceAsync(tx, a, "IV", "VO", AsOf.AddDays(-3), 0m, 0m);
        await InvoiceAsync(tx, a, "IV", "OP", AsOf.AddDays(1), 70m, 70m);
        var settled = await InvoiceAsync(tx, b, "IV", "OP", AsOf.AddDays(-1), 30m, 0m);
        await InvoiceAsync(tx, c, "IV", "OP", AsOf.AddDays(-2), 70m, 70m, "KRW", 0.05m);

        await ReceiptAsync(tx, a, paid, AsOf, 150m, 10m);
        await ReceiptAsync(tx, a, paid, AsOf.AddDays(1), 100m, 0m);
        await ReceiptAsync(tx, b, settled, AsOf, 30m, 0m);
        await tx.Connection!.ExecuteAsync(
            """
            WITH x AS (INSERT INTO sd_cm_apply (sales_invoice_id, total_amt, cls_dt, apply_flag, created_by, updated_by)
                       VALUES (@credited, 60, @asOf, 'Y', 't', 't') RETURNING id)
            INSERT INTO sd_cm_clear (cm_apply_id, credit_memo_id, cls_dt, cls_amt, credit_amt, created_by, updated_by)
            SELECT id, @memo, @asOf, 60, 100, 't', 't' FROM x
            """,
            new { credited, memo, asOf = AsOf }, tx);
        return new Seeded(prefix, a, b, c);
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
        IDbTransaction tx, long customer, string type, string status, DateOnly dnDt, decimal total, decimal balance,
        string currency = "USD", decimal rate = 1m) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, due_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                          supply_amt, tot_base_amt, warehouse_id, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @dnDt, @dnDt, @total, @balance, @type, @status, @currency, @rate, @total, @total * @rate,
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
            },
            tx);
}
