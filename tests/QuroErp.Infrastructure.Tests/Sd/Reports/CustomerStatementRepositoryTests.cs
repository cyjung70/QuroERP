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
/// Customer statement reads on real PostgreSQL (SD-UC-038, SD-UC-039, TASK-SD-047). Each test writes its own customers with
/// invoices, a Credit Memo, receipts and a Credit Memo application in one transaction that is rolled back, then reads them with the
/// repository and the rules the service uses. The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class CustomerStatementRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly To = new(2026, 12, 5);
    private static readonly DateOnly From = To.AddDays(-30);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);

    private ICustomerStatementRepository Repository => db.Get<ICustomerStatementRepository>();

    // Invoice numbers are the prefix and 1 to 7 in the order below. Customer A: invoice 1 (500, before the period); invoice 2 (200)
    // and the Credit Memo (−100) in the period; one receipt on the period end pays 150 + 10 discount on invoice 1 and 20 on invoice
    // 2; 60 of the Credit Memo is applied to invoice 2 on the period end; invoice 1 gets 100 more the day after; a void invoice; an
    // invoice dated after the period. Customer B: an invoice of 30 fully paid on the period end. Customer C: an invoice of 70 in KRW.
    [DatabaseFact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UC-038-T01"), Trait("Rule", "SD-BR-807")]
    public async Task Summary_LeavesOutA0Balance_VoidAndLaterDocuments_AndTheNameMatchesFromItsStart()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var filter = new CustomerStatementFilter(To, data.Prefix, null, null);
        var result = CustomerStatementReport.Summarize(
            await Repository.FindDocumentsAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindClearingsAsync(filter, db.Company.CompanyId, tx, None), To, 200, "USD", Rounder);

        result.Rows.Select(r => (r.CurrencyCode, r.CustomerName, r.BalAmt)).Should().Equal(
            ("KRW", data.Prefix + "C", 70m), ("USD", data.Prefix + "A", 420m));
        (await Repository.FindDocumentsAsync(new(To, "X" + data.Prefix, null, null), db.Company.CompanyId, tx, None))
            .Should().BeEmpty("the name matches from its start");
    }

    [DatabaseFact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UC-039-T01"), Trait("Id", "SD-UC-039-T02"), Trait("Id", "SD-UC-039-T03"),
     Trait("Rule", "SD-BR-807")]
    public async Task Statement_ShowsAReceiptLinePerInvoice_TheCreditApplication_AndTheReceiptsMethod()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var filter = new CustomerStatementFilter(To, null, "USD", [data.A, data.B]);
        var result = CustomerStatementReport.Statements(
            await Repository.FindDocumentsAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindClearingsAsync(filter, db.Company.CompanyId, tx, None), From, To, "USD", Rounder);

        var a = result.Statements.Single(s => s.CustomerId == data.A);
        a.Lines.Select(l => (l.LineType, l.InvAmt, l.RcptAmt, l.DcAmt, l.CreditAmt, l.BalAmt)).Should().Equal(
            ("IV", 200m, 0m, 0m, 0m, 700m),
            ("CM", -100m, 0m, 0m, 0m, 600m),
            ("RC", 0m, 150m, 10m, 0m, 440m),
            ("RC", 0m, 20m, 0m, 0m, 420m),
            ("CA", 0m, 0m, 0m, 60m, 360m),
            ("CU", 0m, 0m, 0m, -60m, 420m));
        var receipts = a.Lines.Where(l => l.LineType == CustomerStatementLineType.Receipt).ToList();
        receipts.Select(l => l.TypeNo).Distinct().Should().ContainSingle().Which.Should().Be(data.ReceiptNo);
        receipts.Select(l => (l.PayMethod, l.RefNo)).Should().AllBeEquivalentTo(("CHECK", "REF-1"));
        a.Lines.Single(l => l.LineType == CustomerStatementLineType.CreditApplied).Should()
            .Match<CustomerStatementLine>(l => l.TypeNo == data.MemoNo && l.DnNo == data.CreditedNo);
        a.Lines.Single(l => l.LineType == CustomerStatementLineType.CreditUsed).Should()
            .Match<CustomerStatementLine>(l => l.TypeNo == data.CreditedNo && l.DnNo == data.MemoNo);
        a.Amounts.Should().Be(new CustomerStatementAmounts(500m, 100m, 170m, 10m, 0m, 180m, 420m));
        // B has no opening balance and closes at 0, but its period lines show
        result.Statements.Single(s => s.CustomerId == data.B).Amounts.Should().Be(new CustomerStatementAmounts(0m, 30m, 30m, 0m, 0m, 30m, 0m));
        (await Repository.FindCustomerNamesAsync([data.C, data.A, data.B], db.Company.CompanyId, tx, None))
            .Should().Equal(data.Prefix + "A", data.Prefix + "B", data.Prefix + "C");
    }

    [DatabaseFact, Trait("Id", "SD-UT-801"), Trait("Id", "SD-UC-038-T03"), Trait("Rule", "SD-BR-801")]
    public async Task AFuturePeriodEnd_GivesEachDocumentItsCurrentBalance()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);
        var later = To.AddDays(400);

        var filter = new CustomerStatementFilter(later, null, null, [data.A, data.B, data.C]);
        var result = CustomerStatementReport.Statements(
            await Repository.FindDocumentsAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindClearingsAsync(filter, db.Company.CompanyId, tx, None), To.AddDays(-400), later, "USD", Rounder);
        var stored = (await tx.Connection!.QueryAsync<(string DnNo, decimal BalAmt)>(
            "SELECT dn_no, bal_amt FROM sd_sales_invoice WHERE customer_id = ANY(@Ids) AND status <> 'VO'",
            new { Ids = new[] { data.A, data.B, data.C } }, tx)).ToDictionary(r => r.DnNo, r => r.BalAmt);

        result.Statements.SelectMany(s => s.Lines).Where(l => l.AmtDue is not null).ToDictionary(l => l.DnNo, l => l.AmtDue!.Value)
            .Should().BeEquivalentTo(stored);
    }

    [DatabaseFact, Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public async Task TheCurrency_TheCustomers_AndTheCompany_LimitTheDocuments()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var krw = await Repository.FindDocumentsAsync(new(To, data.Prefix, "KRW", null), db.Company.CompanyId, tx, None);
        var b = await Repository.FindDocumentsAsync(new(To, null, null, [data.B]), db.Company.CompanyId, tx, None);
        var other = await Repository.FindDocumentsAsync(new(To, data.Prefix, null, null), db.Company.CompanyId + 1_000_000, tx, None);
        var otherLines = await Repository.FindClearingsAsync(new(To, data.Prefix, null, null), db.Company.CompanyId + 1_000_000, tx, None);

        krw.Should().ContainSingle().Which.Should().Match<ArAgingDocument>(d => d.TotAmt == 70m && d.CustomerId == data.C);
        b.Select(d => d.TotAmt).Should().Equal(30m);
        other.Should().BeEmpty();
        otherLines.Should().BeEmpty();
        (await Repository.FindCustomerNamesAsync([data.A], db.Company.CompanyId + 1_000_000, tx, None)).Should().BeEmpty();
    }

    private sealed record Seeded(string Prefix, long A, long B, long C, string ReceiptNo, string CreditedNo, string MemoNo);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "CST" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var (a, b, c) = await tx.Connection!.QuerySingleAsync<(long A, long B, long C)>(
            """
            WITH a AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'A', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'B', 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'C', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b), (SELECT id FROM c)
            """,
            new { prefix }, tx);

        // bal_amt is the current balance after every line below (SD-BR-253, SD-BR-261)
        var (paid, _) = await InvoiceAsync(tx, prefix + "1", a, "IV", "OP", To.AddDays(-40), 500m, 240m);
        var (credited, creditedNo) = await InvoiceAsync(tx, prefix + "2", a, "IV", "OP", To.AddDays(-5), 200m, 120m);
        var (memo, memoNo) = await InvoiceAsync(tx, prefix + "3", a, "CM", "OP", To.AddDays(-3), -100m, -40m);
        await InvoiceAsync(tx, prefix + "4", a, "IV", "VO", To.AddDays(-3), 0m, 0m);
        await InvoiceAsync(tx, prefix + "5", a, "IV", "OP", To.AddDays(1), 70m, 70m);
        var (settled, _) = await InvoiceAsync(tx, prefix + "6", b, "IV", "OP", To.AddDays(-1), 30m, 0m);
        await InvoiceAsync(tx, prefix + "7", c, "IV", "OP", To.AddDays(-2), 70m, 70m, "KRW", 0.05m);

        var receiptNo = await ReceiptAsync(tx, a, To, [(paid, 150m, 10m), (credited, 20m, 0m)]);
        await ReceiptAsync(tx, a, To.AddDays(1), [(paid, 100m, 0m)]);
        await ReceiptAsync(tx, b, To, [(settled, 30m, 0m)]);
        await tx.Connection!.ExecuteAsync(
            """
            WITH x AS (INSERT INTO sd_cm_apply (sales_invoice_id, total_amt, cls_dt, apply_flag, created_by, updated_by)
                       VALUES (@credited, 60, @to, 'Y', 't', 't') RETURNING id)
            INSERT INTO sd_cm_clear (cm_apply_id, credit_memo_id, cls_dt, cls_amt, credit_amt, created_by, updated_by)
            SELECT id, @memo, @to, 60, 100, 't', 't' FROM x
            """,
            new { credited, memo, to = To }, tx);
        return new Seeded(prefix, a, b, c, receiptNo, creditedNo, memoNo);
    }

    // A receipt with a line per invoice
    private static async Task<string> ReceiptAsync(
        IDbTransaction tx, long customer, DateOnly clsDt, IReadOnlyList<(long Invoice, decimal Amount, decimal Discount)> lines)
    {
        var no = "CR" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var receipt = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_ar_receipt (cls_ar_no, customer_id, total_amt, cls_dt, pay_method, ref_no, currency_code, exchange_rate,
                                       business_place_id, created_by, updated_by)
            SELECT @no, @customer, @total, @clsDt, 'CHECK', 'REF-1', 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { no, customer, total = lines.Sum(l => l.Amount), clsDt }, tx);
        for (var i = 0; i < lines.Count; i++)
        {
            await tx.Connection!.ExecuteAsync(
                """
                INSERT INTO sd_ar_clear (ar_receipt_id, seq, sales_invoice_id, cls_dt, cls_amt, dc_amt, created_by, updated_by)
                VALUES (@receipt, @seq, @invoice, @clsDt, @amount, @discount, 't', 't')
                """,
                new { receipt, seq = i + 1, invoice = lines[i].Invoice, clsDt, amount = lines[i].Amount, discount = lines[i].Discount }, tx);
        }
        return no;
    }

    private static async Task<(long Id, string DnNo)> InvoiceAsync(
        IDbTransaction tx, string no, long customer, string type, string status, DateOnly dnDt, decimal total, decimal balance,
        string currency = "USD", decimal rate = 1m)
    {
        var id = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, due_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                          supply_amt, tot_base_amt, warehouse_id, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @dnDt, @dnDt, @total, @balance, @type, @status, @currency, @rate, @total, @total * @rate,
                   (SELECT id FROM bc_warehouse WHERE is_default), id, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { no, customer, dnDt, total, balance, type, status, currency, rate }, tx);
        return (id, no);
    }
}
