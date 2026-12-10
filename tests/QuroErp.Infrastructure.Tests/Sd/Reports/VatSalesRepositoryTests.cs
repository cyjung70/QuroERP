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
/// KR sales VAT reads on real PostgreSQL (SD-UC-050, TASK-SD-062). Each test writes its own customers, tax codes, invoices and a
/// Credit Memo under a new prefix in one transaction that is rolled back, then reads them with the repository and the rules the
/// service uses. Only the customers the test wrote are kept. The base currency is KRW.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class VatSalesRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly From = new(2026, 10, 1);
    private static readonly DateOnly To = new(2026, 12, 31);
    private static readonly AmountRounder Rounder = new([new Currency("KRW", 0), new Currency("USD", 2)]);

    private IVatSalesRepository Repository => db.Get<IVatSalesRepository>();

    // Business customer A: an invoice in the period with two taxable lines and a zero rate line; a Credit Memo in the period; a void
    // invoice; an invoice before the period; an invoice with a NONE line. Individual customer B: a taxable line and an exempt line.
    [DatabaseFact, Trait("Id", "SD-UT-983"), Trait("Id", "SD-UT-984"), Trait("Id", "SD-UC-050-T01"), Trait("Id", "SD-UC-050-T02"),
     Trait("Id", "SD-UC-050-T04"), Trait("Rule", "SD-BR-983"), Trait("Rule", "SD-BR-984")]
    public async Task Report_SumsTheKindsOfThePeriod_CreditMemoNegative_AndLeavesOutVoidEarlierNonVatAndIndividuals()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var lines = (await Repository.FindLinesAsync(new(From, To, null), db.Company.CompanyId, tx, None))
            .Where(l => l.CustomerId == data.A || l.CustomerId == data.B).ToList();
        var result = VatSalesReport.Build(lines, "KRW", Rounder);

        result.Kinds.Select(k => (k.TaxKind, k.Amounts)).Should().Equal(
            ("VAT_STANDARD", new VatSalesAmounts(100_000m + 40_000m - 20_000m + 60_000m, 10_000m + 4_000m - 2_000m + 6_000m,
                120_000m, 12_000m, 60_000m, 6_000m)),
            ("VAT_ZERO", new VatSalesAmounts(50_000m, 0m, 50_000m, 0m, 0m, 0m)),
            ("VAT_EXEMPT", new VatSalesAmounts(30_000m, 0m, 0m, 0m, 30_000m, 0m)));
        result.Customers.Select(c => (c.CName, c.BusinessRegNo, c.InvoiceCount, c.SupplyAmt, c.TaxAmt)).Should().Equal(
            (data.Prefix + "A", "1234567891", 2, 170_000m, 12_000m));
        result.TaxInvoices.Select(t => (t.DnNo, t.DnDt, t.CeoName, t.SupplyAmt, t.TaxAmt, t.ItemName, t.OtherItemCount)).Should().Equal(
            (data.Invoice, From.AddDays(10), "KIM", 190_000m, 14_000m, "WIDGET A", 2),
            (data.Memo, From.AddDays(20), "KIM", -20_000m, -2_000m, "WIDGET A", 0));
    }

    [DatabaseFact, Trait("Id", "SD-UT-983"), Trait("Rule", "SD-BR-983")]
    public async Task TheCustomer_ThePeriod_AndTheCompany_LimitTheLines()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var b = await Repository.FindLinesAsync(new(From, To, data.B), db.Company.CompanyId, tx, None);
        var earlier = await Repository.FindLinesAsync(new(From.AddMonths(-3), From.AddDays(-1), data.A), db.Company.CompanyId, tx, None);
        var other = await Repository.FindLinesAsync(new(From, To, data.A), db.Company.CompanyId + 1_000_000, tx, None);

        b.Select(l => (l.TaxKind, l.SupplyAmt, l.TaxPartyType, l.ExchangeRate)).Should().BeEquivalentTo(
            [("VAT_STANDARD", 60_000m, "INDIVIDUAL", 1m), ("VAT_EXEMPT", 30_000m, "INDIVIDUAL", 1m)]);
        earlier.Select(l => l.SupplyAmt).Should().Equal(70_000m);
        other.Should().BeEmpty();
        (await Repository.FindCustomerNameAsync(data.A, db.Company.CompanyId, tx, None)).Should().Be(data.Prefix + "A");
    }

    private sealed record Seeded(string Prefix, long A, long B, string Invoice, string Memo);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "VAT" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var c = tx.Connection!;
        var (a, b) = await c.QuerySingleAsync<(long A, long B)>(
            """
            WITH a AS (INSERT INTO bc_customer (c_name, tax_party_type, business_reg_no, ceo_name, created_by, updated_by)
                       VALUES (@prefix || 'A', 'BUSINESS', '1234567891', 'KIM', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_customer (c_name, tax_party_type, created_by, updated_by)
                       VALUES (@prefix || 'B', 'INDIVIDUAL', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b)
            """,
            new { prefix }, tx);
        var taxes = new Dictionary<string, long>();
        foreach (var (kind, rate) in new[] { ("VAT_STANDARD", 10m), ("VAT_ZERO", 0m), ("VAT_EXEMPT", 0m), ("NONE", 0m) })
        {
            taxes[kind] = await c.QuerySingleAsync<long>(
                "INSERT INTO bc_tax_code (tax_code, tax_kind, rate, created_by, updated_by) VALUES (@code, @kind, @rate, 't', 't') RETURNING id",
                new { code = prefix + kind, kind, rate }, tx);
        }

        var (invoice, invoiceNo) = await DocumentAsync(tx, a, "IV", "OP", From.AddDays(10));
        await LineAsync(tx, invoice, 1, taxes["VAT_STANDARD"], 100_000m, 10_000m, "WIDGET A");
        await LineAsync(tx, invoice, 2, taxes["VAT_STANDARD"], 40_000m, 4_000m, "WIDGET B");
        await LineAsync(tx, invoice, 3, taxes["VAT_ZERO"], 50_000m, 0m, "WIDGET C");
        var (memo, memoNo) = await DocumentAsync(tx, a, "CM", "OP", From.AddDays(20));
        await LineAsync(tx, memo, 1, taxes["VAT_STANDARD"], -20_000m, -2_000m, "WIDGET A");
        var (voided, _) = await DocumentAsync(tx, a, "IV", "VO", From.AddDays(5));
        await LineAsync(tx, voided, 1, taxes["VAT_STANDARD"], 999_000m, 99_900m, "WIDGET A");
        var (earlier, _) = await DocumentAsync(tx, a, "IV", "CL", From.AddDays(-1));
        await LineAsync(tx, earlier, 1, taxes["VAT_STANDARD"], 70_000m, 7_000m, "WIDGET A");
        var (none, _) = await DocumentAsync(tx, a, "IV", "OP", From.AddDays(30));
        await LineAsync(tx, none, 1, taxes["NONE"], 88_000m, 0m, "WIDGET A");

        var (retail, _) = await DocumentAsync(tx, b, "IV", "OP", To);
        await LineAsync(tx, retail, 1, taxes["VAT_STANDARD"], 60_000m, 6_000m, "WIDGET A");
        await LineAsync(tx, retail, 2, taxes["VAT_EXEMPT"], 30_000m, 0m, "BOOK");
        return new Seeded(prefix, a, b, invoiceNo, memoNo);
    }

    // A document in KRW at rate 1 of the default warehouse and business place
    private static async Task<(long Id, string No)> DocumentAsync(IDbTransaction tx, long customer, string type, string status, DateOnly dnDt)
    {
        var no = type + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var id = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, type, status, currency_code, exchange_rate, warehouse_id,
                                          business_place_id, created_by, updated_by)
            SELECT @no, @customer, @dnDt, @type, @status, 'KRW', 1, (SELECT id FROM bc_warehouse WHERE is_default ORDER BY id LIMIT 1),
                   id, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { no, customer, dnDt, type, status }, tx);
        return (id, no);
    }

    // A line without an item master (a description line), so it needs no Lot; the item is the line's written name
    private static Task<int> LineAsync(IDbTransaction tx, long invoice, int seq, long taxCode, decimal supply, decimal tax, string itemName) =>
        tx.Connection!.ExecuteAsync(
            $"""
            INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_name, dn_qty, dn_prc, dn_amt, supply_amt, tax_amt, tax_code_id,
                                               warehouse_id, location_id, created_by, updated_by)
            SELECT @invoice, @seq, @itemName, 1, @supply, @supply, @supply, @tax, @taxCode, w.id, {StarKeys.Location("w.id")}, 't', 't'
            FROM (SELECT id FROM bc_warehouse WHERE is_default ORDER BY id LIMIT 1) w
            """,
            new { invoice, seq, itemName, supply, tax, taxCode }, tx);
}
