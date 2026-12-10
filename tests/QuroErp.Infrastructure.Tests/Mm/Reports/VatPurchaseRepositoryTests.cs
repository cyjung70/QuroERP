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
/// KR purchase VAT reads on real PostgreSQL (MM-UC-029, TASK-MM-042). Each test writes its own vendors, tax codes, supplier invoices
/// and a Debit Memo in one transaction that is rolled back, then reads them with the repository and the rules the service uses.
/// The base currency is KRW.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class VatPurchaseRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly From = new(2026, 10, 1);
    private static readonly DateOnly To = new(2026, 12, 31);
    private static readonly AmountRounder Rounder = new([new Currency("KRW", 0), new Currency("USD", 2)]);

    private IVatPurchaseRepository Repository => db.Get<IVatPurchaseRepository>();

    // Vendor A: an invoice in the period with a taxable deductible line, a taxable non-deductible line and a zero rate line; a
    // Debit Memo in the period; a void invoice; an invoice before the period; an invoice with a NONE line. Vendor B: an exempt line
    // and a USD taxable line at 1,400.
    [DatabaseFact, Trait("Id", "MM-UT-982"), Trait("Id", "MM-UC-029-T01"), Trait("Id", "MM-UC-029-T02"), Trait("Id", "MM-UC-029-T03"),
     Trait("Rule", "MM-BR-982")]
    public async Task Report_SumsTheKindsOfThePeriod_DebitMemoNegative_AndLeavesOutVoidEarlierAndNonVatLines()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var lines = (await Repository.FindLinesAsync(new(From, To, null), db.Company.CompanyId, tx, None))
            .Where(l => l.VendorId == data.A || l.VendorId == data.B).ToList();
        var result = VatPurchaseReport.Build(lines, "KRW", Rounder);

        result.Kinds.Select(k => (k.TaxKind, k.Amounts.SupplyAmt, k.Amounts.TaxAmt, k.Amounts.DeductibleTaxAmt, k.Amounts.NonDeductibleTaxAmt))
            .Should().Equal(
                ("VAT_STANDARD", 100_000m + 40_000m - 20_000m + 140_000m, 10_000m + 4_000m - 2_000m + 14_000m, 22_000m, 4_000m),
                ("VAT_ZERO", 50_000m, 0m, 0m, 0m),
                ("VAT_EXEMPT", 30_000m, 0m, 0m, 0m));
        result.Vendors.Select(v => (v.VName, v.BusinessRegNo, v.InvoiceCount, v.SupplyAmt, v.TaxAmt)).Should().Equal(
            (data.Prefix + "A", "1234567891", 2, 170_000m, 12_000m),
            (data.Prefix + "B", (string?)null, 1, 140_000m, 14_000m));
    }

    [DatabaseFact, Trait("Id", "MM-UT-982"), Trait("Rule", "MM-BR-982")]
    public async Task TheVendor_ThePeriod_AndTheCompany_LimitTheLines()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var b = await Repository.FindLinesAsync(new(From, To, data.B), db.Company.CompanyId, tx, None);
        var earlier = await Repository.FindLinesAsync(new(From.AddMonths(-3), From.AddDays(-1), data.A), db.Company.CompanyId, tx, None);
        var other = await Repository.FindLinesAsync(new(From, To, data.A), db.Company.CompanyId + 1_000_000, tx, None);

        b.Select(l => (l.TaxKind, l.SupplyAmt, l.ExchangeRate)).Should().BeEquivalentTo(
            [("VAT_EXEMPT", 30_000m, 1m), ("VAT_STANDARD", 100m, 1_400m)]);
        earlier.Select(l => l.SupplyAmt).Should().Equal(70_000m);
        other.Should().BeEmpty();
        (await Repository.FindVendorNameAsync(data.A, db.Company.CompanyId, tx, None)).Should().Be(data.Prefix + "A");
    }

    private sealed record Seeded(string Prefix, long A, long B);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "VAT" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var c = tx.Connection!;
        var (a, b) = await c.QuerySingleAsync<(long A, long B)>(
            """
            WITH a AS (INSERT INTO bc_vendor (v_name, business_reg_no, created_by, updated_by) VALUES (@prefix || 'A', '1234567891', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_vendor (v_name, created_by, updated_by) VALUES (@prefix || 'B', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b)
            """,
            new { prefix }, tx);
        var item = await c.QuerySingleAsync<long>(
            "INSERT INTO bc_item (item_cd, created_by, updated_by) VALUES (@prefix, 't', 't') RETURNING id", new { prefix }, tx);
        var taxes = new Dictionary<string, long>();
        foreach (var (kind, rate) in new[] { ("VAT_STANDARD", 10m), ("VAT_ZERO", 0m), ("VAT_EXEMPT", 0m), ("NONE", 0m) })
        {
            taxes[kind] = await c.QuerySingleAsync<long>(
                "INSERT INTO bc_tax_code (tax_code, tax_kind, rate, created_by, updated_by) VALUES (@code, @kind, @rate, 't', 't') RETURNING id",
                new { code = prefix + kind, kind, rate }, tx);
        }

        var invoice = await InvoiceAsync(tx, a, "INV", "OP", From.AddDays(10));
        await LineAsync(tx, item, invoice, 1, taxes["VAT_STANDARD"], 100_000m, 10_000m, true);
        await LineAsync(tx, item, invoice, 2, taxes["VAT_STANDARD"], 40_000m, 4_000m, false);
        await LineAsync(tx, item, invoice, 3, taxes["VAT_ZERO"], 50_000m, 0m, true);
        var memo = await InvoiceAsync(tx, a, "DM", "OP", From.AddDays(20));
        await LineAsync(tx, item, memo, 1, taxes["VAT_STANDARD"], -20_000m, -2_000m, true);
        var voided = await InvoiceAsync(tx, a, "INV", "VO", From.AddDays(5));
        await LineAsync(tx, item, voided, 1, taxes["VAT_STANDARD"], 999_000m, 99_900m, true);
        var earlier = await InvoiceAsync(tx, a, "INV", "OP", From.AddDays(-1));
        await LineAsync(tx, item, earlier, 1, taxes["VAT_STANDARD"], 70_000m, 7_000m, true);
        var none = await InvoiceAsync(tx, a, "INV", "OP", From.AddDays(30));
        await LineAsync(tx, item, none, 1, taxes["NONE"], 88_000m, 0m, true);

        var exempt = await InvoiceAsync(tx, b, "INV", "OP", To);
        await LineAsync(tx, item, exempt, 1, taxes["VAT_EXEMPT"], 30_000m, 0m, true);
        var usd = await InvoiceAsync(tx, b, "INV", "OP", From, "USD", 1_400m);
        await LineAsync(tx, item, usd, 1, taxes["VAT_STANDARD"], 100m, 10m, true);
        return new Seeded(prefix, a, b);
    }

    private static Task<long> InvoiceAsync(
        IDbTransaction tx, long vendor, string type, string status, DateOnly invoiceDt, string currency = "KRW", decimal rate = 1m) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO mm_supplier_invoice (invoice_no, type, vendor_id, business_place_id, ref_no, invoice_dt, due_dt, currency_code,
                                             exchange_rate, status, created_by, updated_by)
            SELECT @no, @type, @vendor, id, @no, @invoiceDt, @invoiceDt, @currency, @rate, @status, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { no = "VI" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), type, vendor, invoiceDt, currency, rate, status },
            tx);

    private static Task<int> LineAsync(IDbTransaction tx, long item, long invoice, int seq, long taxCode, decimal supply, decimal tax, bool deductible)
    {
        return tx.Connection!.ExecuteAsync(
            """
            INSERT INTO mm_supplier_invoice_line (supplier_invoice_id, seq, item_id, qty, prc, tax_code_id, supply_amt, tax_amt, deductible,
                                                  created_by, updated_by)
            VALUES (@invoice, @seq, @item, 1, @supply, @taxCode, @supply, @tax, @deductible, 't', 't')
            """,
            new { invoice, seq, item, supply, tax, taxCode, deductible }, tx);
    }
}
