using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Mm.Reports;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm.Reports;

/// <summary>
/// AP status reads on real PostgreSQL (MM-UC-022, TASK-MM-033). Each test writes its own vendors with supplier invoices, a Debit
/// Memo and payments in one transaction that is rolled back, then reads them with the repository and the rules the service uses.
/// The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class ApStatusRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly AsOf = new(2026, 12, 5);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);

    private IApStatusRepository Repository => db.Get<IApStatusRepository>();

    // Vendor A: invoice 1 (500, due 30 days ago) paid 160 on the as-of date and 100 the day after; invoice 2 (200, due in 25 days)
    // offset by 60 of the Debit Memo (−100, due 10 days ago) in one payment on the as-of date; an invoice paid in full; a void
    // invoice; an invoice dated after the as-of date; a KRW invoice. Vendor B: one invoice of 30.
    [DatabaseFact, Trait("Id", "MM-UT-971"), Trait("Id", "MM-UT-974"), Trait("Id", "MM-UC-022-T03"), Trait("Rule", "MM-BR-971")]
    public async Task Lines_CountThePaymentsByTheirLineDate_AndLeaveOutPaidVoidAndLaterInvoices()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var result = await LinesAsync(tx, AsOf);
        var mine = result.Rows.Where(r => r.VendorId == data.A || r.VendorId == data.B).ToList();

        mine.Select(r => (r.CurrencyCode, r.VendorId, r.Type, r.Aging, r.Bucket, r.TotAmt, r.BalAmt)).Should().Equal(
            ("KRW", data.A, "INV", -28, 0, 10_000m, 10_000m),
            ("USD", data.B, "INV", -29, 0, 30m, 30m),
            ("USD", data.A, "INV", -25, 0, 200m, 140m),
            ("USD", data.A, "DM", 10, 1, -100m, -40m),
            ("USD", data.A, "INV", 30, 1, 500m, 340m));
        mine.Should().OnlyContain(r => r.RefNo.StartsWith("REF", StringComparison.Ordinal));
    }

    [DatabaseFact, Trait("Id", "MM-UT-971"), Trait("Rule", "MM-BR-971")]
    public async Task AnAsOfDateAfterToday_GivesTheCurrentBalances()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);
        var later = AsOf.AddDays(400);

        var result = await LinesAsync(tx, later);
        var stored = (await tx.Connection!.QueryAsync<(long Id, decimal BalAmt)>(
            "SELECT id, bal_amt FROM mm_supplier_invoice WHERE vendor_id = @A AND status <> 'VO' AND bal_amt <> 0",
            new { data.A }, tx)).ToDictionary(r => r.Id, r => r.BalAmt);

        result.Rows.Where(r => r.VendorId == data.A).ToDictionary(r => r.DocumentId, r => r.BalAmt).Should().BeEquivalentTo(stored);
    }

    [DatabaseFact, Trait("Id", "MM-UT-981"), Trait("Rule", "MM-BR-981")]
    public async Task TheDocuments_KeepTheirCurrencyAndBaseTotal_AndAreTheCompanysOnly()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var mine = (await Repository.FindDocumentsAsync(AsOf, db.Company.CompanyId, tx, None)).Where(d => d.VendorId == data.A).ToList();
        var other = await Repository.FindDocumentsAsync(AsOf, db.Company.CompanyId + 1_000_000, tx, None);
        var otherClearings = await Repository.FindClearingsAsync(AsOf, db.Company.CompanyId + 1_000_000, tx, None);

        mine.Should().HaveCount(5).And.OnlyContain(d => d.VendorName == data.Prefix + "A");
        mine.Single(d => d.CurrencyCode == "KRW").Should().Match<ApStatusDocument>(d => d.TotAmt == 10_000m && d.TotBaseAmt == 7.4m);
        mine.Single(d => d.IsDebitMemo).TotAmt.Should().Be(-100m);
        other.Should().BeEmpty();
        otherClearings.Should().BeEmpty();
    }

    private async Task<ApStatusResult> LinesAsync(IDbTransaction tx, DateOnly asOf) =>
        ApStatusReport.Lines(
            await Repository.FindDocumentsAsync(asOf, db.Company.CompanyId, tx, None),
            await Repository.FindClearingsAsync(asOf, db.Company.CompanyId, tx, None), asOf, 30, "USD", Rounder);

    private sealed record Seeded(string Prefix, long A, long B);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "APS" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var (a, b) = await tx.Connection!.QuerySingleAsync<(long A, long B)>(
            """
            WITH a AS (INSERT INTO bc_vendor (v_name, created_by, updated_by) VALUES (@prefix || 'A', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_vendor (v_name, created_by, updated_by) VALUES (@prefix || 'B', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b)
            """,
            new { prefix }, tx);

        // bal_amt is the current balance after every payment line below (MM-BR-755)
        var paid = await InvoiceAsync(tx, a, "INV", "PA", AsOf.AddDays(-40), AsOf.AddDays(-30), 500m, 240m);
        var offset = await InvoiceAsync(tx, a, "INV", "PA", AsOf.AddDays(-5), AsOf.AddDays(25), 200m, 140m);
        var memo = await InvoiceAsync(tx, a, "DM", "PA", AsOf.AddDays(-15), AsOf.AddDays(-10), -100m, -40m);
        var closed = await InvoiceAsync(tx, a, "INV", "CL", AsOf.AddDays(-20), AsOf.AddDays(-20), 45m, 0m);
        await InvoiceAsync(tx, a, "INV", "VO", AsOf.AddDays(-3), AsOf.AddDays(-3), 90m, 90m);
        await InvoiceAsync(tx, a, "INV", "OP", AsOf.AddDays(1), AsOf.AddDays(31), 70m, 70m);
        await InvoiceAsync(tx, a, "INV", "OP", AsOf.AddDays(-2), AsOf.AddDays(28), 10_000m, 10_000m, "KRW", 0.00074m, 7.4m);
        await InvoiceAsync(tx, b, "INV", "OP", AsOf.AddDays(-1), AsOf.AddDays(29), 30m, 30m);

        await PaymentAsync(tx, a, AsOf, (paid, 160m));
        await PaymentAsync(tx, a, AsOf.AddDays(1), (paid, 100m));
        await PaymentAsync(tx, a, AsOf, (offset, 60m), (memo, -60m));
        await PaymentAsync(tx, a, AsOf.AddDays(-10), (closed, 45m));
        return new Seeded(prefix, a, b);
    }

    // A payment with one line per invoice, each dated as the payment
    private static async Task PaymentAsync(IDbTransaction tx, long vendor, DateOnly clsDt, params (long Invoice, decimal Amount)[] lines)
    {
        var total = lines.Sum(l => l.Amount);
        var payment = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO mm_ap_payment (cls_ap_no, vendor_id, pay_method, cls_dt, total_amt, pay_amt, currency_code, exchange_rate,
                                       business_place_id, created_by, updated_by)
            SELECT @no, @vendor, 'CHECK', @clsDt, @total, @total, 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default RETURNING id
            """,
            new { no = "CP" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), vendor, clsDt, total }, tx);
        var seq = 0;
        foreach (var (invoice, amount) in lines)
        {
            await tx.Connection!.ExecuteAsync(
                """
                INSERT INTO mm_ap_clear (ap_payment_id, seq, supplier_invoice_id, cls_dt, cls_amt, created_by, updated_by)
                VALUES (@payment, @seq, @invoice, @clsDt, @amount, 't', 't')
                """,
                new { payment, seq = ++seq, invoice, clsDt, amount }, tx);
        }
    }

    private static Task<long> InvoiceAsync(
        IDbTransaction tx, long vendor, string type, string status, DateOnly invoiceDt, DateOnly dueDt, decimal total, decimal balance,
        string currency = "USD", decimal rate = 1m, decimal? baseTotal = null)
    {
        var no = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        return tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO mm_supplier_invoice (invoice_no, type, vendor_id, business_place_id, ref_no, invoice_dt, due_dt, currency_code,
                                             exchange_rate, supply_amt, tot_amt, tot_base_amt, cls_amt, bal_amt, status, created_by,
                                             updated_by)
            SELECT 'VI' || @no, @type, @vendor, id, 'REF' || @no, @invoiceDt, @dueDt, @currency, @rate, @total, @total, @baseTotal,
                   @total - @balance, @balance, @status, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new
            {
                no,
                vendor,
                type,
                status,
                invoiceDt,
                dueDt,
                total,
                balance,
                currency,
                rate,
                baseTotal = baseTotal ?? total,
            },
            tx);
    }
}
