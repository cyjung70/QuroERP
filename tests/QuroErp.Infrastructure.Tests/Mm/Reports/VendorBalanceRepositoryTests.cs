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
/// Vendor balance reads on real PostgreSQL (MM-UC-016, MM-UC-023, TASK-MM-024). Each test writes its own vendors with supplier
/// invoices and a Debit Memo in one transaction that is rolled back, then reads them with the repository and the rules the
/// service uses. The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class VendorBalanceRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly From = new(2026, 8, 7);
    private static readonly DateOnly To = new(2026, 12, 5);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);

    private IVendorBalanceRepository Repository => db.Get<IVendorBalanceRepository>();

    // Vendor A: an invoice of 500 with 160 paid, a paid-up invoice, a void invoice, an invoice before the period, a Debit Memo of
    // −20 and a KRW invoice. Vendor B: one invoice of 30.
    [DatabaseFact, Trait("Id", "MM-UT-978"), Trait("Id", "MM-UC-016-T01"), Trait("Rule", "MM-BR-978")]
    public async Task Summary_SumsTheOpenInvoicesOfThePeriod_LeavingOutVoidPaidUpAndEarlierOnes()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var documents = await Repository.FindDocumentsAsync(new(From, To, data.Prefix, null, null), db.Company.CompanyId, tx, None);
        var result = VendorBalanceReport.Summarize(documents, "USD", Rounder);

        result.Rows.Select(r => (r.CurrencyCode, r.VendorId, r.BalAmt)).Should().Equal(
            ("KRW", data.A, 10_000m), ("USD", data.A, 320m), ("USD", data.B, 30m));
        documents.Should().HaveCount(5, "the void invoice and the one before the period are not read");
    }

    [DatabaseFact, Trait("Id", "MM-UT-975"), Trait("Id", "MM-UC-023-T01"), Trait("Id", "MM-UC-023-T04"), Trait("Rule", "MM-BR-975")]
    public async Task Detail_OfSeveralVendors_GivesTheStoredPaidAndBalance_ADebitMemoNegative()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var documents = await Repository.FindDocumentsAsync(
            new(From, To, null, "USD", [data.A, data.B]), db.Company.CompanyId, tx, None);
        var result = VendorBalanceReport.Detail(documents, "USD", Rounder);

        result.Rows.Select(r => (r.VendorId, r.Type, r.Amounts.TotAmt, r.Amounts.ClsAmt, r.Amounts.BalAmt, r.RunAmt)).Should().Equal(
            (data.A, "INV", 500m, 160m, 340m, 340m),
            (data.A, "DM", -20m, 0m, -20m, 320m),
            (data.B, "INV", 30m, 0m, 30m, 30m));
    }

    [DatabaseFact, Trait("Id", "MM-UT-981"), Trait("Rule", "MM-BR-981")]
    public async Task TheVendorName_TheCurrency_TheVendors_AndTheCompany_LimitTheDocuments()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);
        var company = db.Company.CompanyId;

        var b = await Repository.FindDocumentsAsync(new(From, To, data.Prefix + "B", null, null), company, tx, None);
        var krw = await Repository.FindDocumentsAsync(new(From, To, null, "KRW", [data.A]), company, tx, None);
        var other = await Repository.FindDocumentsAsync(new(From, To, data.Prefix, null, null), company + 1_000_000, tx, None);

        b.Select(d => d.TotAmt).Should().Equal(30m);
        krw.Should().ContainSingle().Which.Should().Match<VendorBalanceDocument>(d => d.TotAmt == 10_000m && d.TotBaseAmt == 7.4m);
        other.Should().BeEmpty();
        (await Repository.FindVendorNamesAsync([data.B, data.A], company, tx, None)).Should().Equal(data.Prefix + "A", data.Prefix + "B");
    }

    private sealed record Seeded(string Prefix, long A, long B);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "VB" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var (a, b) = await tx.Connection!.QuerySingleAsync<(long A, long B)>(
            """
            WITH a AS (INSERT INTO bc_vendor (v_name, created_by, updated_by) VALUES (@prefix || 'A', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_vendor (v_name, created_by, updated_by) VALUES (@prefix || 'B', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b)
            """,
            new { prefix }, tx);

        await InvoiceAsync(tx, a, "INV", "PA", To.AddDays(-30), 500m, 160m);
        await InvoiceAsync(tx, a, "INV", "CL", To.AddDays(-20), 80m, 80m);
        await InvoiceAsync(tx, a, "INV", "VO", To.AddDays(-10), 70m, 0m);
        await InvoiceAsync(tx, a, "INV", "OP", From.AddDays(-1), 40m, 0m);
        await InvoiceAsync(tx, a, "DM", "OP", To.AddDays(-5), -20m, 0m);
        await InvoiceAsync(tx, a, "INV", "OP", To, 10_000m, 0m, "KRW", 0.00074m, 7.4m);
        await InvoiceAsync(tx, b, "INV", "OP", From, 30m, 0m);
        return new Seeded(prefix, a, b);
    }

    private static Task<long> InvoiceAsync(
        IDbTransaction tx, long vendor, string type, string status, DateOnly invoiceDt, decimal total, decimal paid,
        string currency = "USD", decimal rate = 1m, decimal? baseTotal = null) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO mm_supplier_invoice (invoice_no, type, vendor_id, business_place_id, ref_no, invoice_dt, due_dt, currency_code,
                                             exchange_rate, supply_amt, tot_amt, tot_base_amt, cls_amt, bal_amt, status, created_by,
                                             updated_by)
            SELECT @no, @type, @vendor, id, @no, @invoiceDt, @invoiceDt + 30, @currency, @rate, @total, @total, @baseTotal, @paid,
                   @total - @paid, @status, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new
            {
                no = "VI" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                type,
                vendor,
                invoiceDt,
                total,
                paid,
                status,
                currency,
                rate,
                baseTotal = baseTotal ?? total,
            },
            tx);
}
