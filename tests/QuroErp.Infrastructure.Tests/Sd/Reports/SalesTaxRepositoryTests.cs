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
/// US Sales Tax reads on real PostgreSQL (SD-UC-049, TASK-SD-061). Each test writes its own tax areas, tax codes, customer and
/// documents under a new prefix in one transaction that is rolled back, then reads them with the repository and the rule the
/// service uses. Only the documents the test wrote are kept. The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class SalesTaxRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly From = new(2026, 11, 1);
    private static readonly DateOnly To = new(2026, 11, 30);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2)]);

    private ISalesTaxRepository Repository => db.Get<ISalesTaxRepository>();

    // In the period: an invoice with a CA-LA line (100, tax 9.50) and a NONE line, a Credit Memo with a CA-LA line (−20, tax −1.90),
    // a NY invoice (300, tax 26.63) and a CA exempt invoice under certificate R-100 (400). A void invoice and an invoice the day
    // before the period are left out.
    [DatabaseFact, Trait("Id", "SD-UT-982"), Trait("Id", "SD-UC-049-T01"), Trait("Id", "SD-UC-049-T02"), Trait("Rule", "SD-BR-982")]
    public async Task Report_SumsTheTaxableExemptAndTax_CreditMemoNegative_AndLeavesOutVoidEarlierAndOtherKinds()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var lines = (await Repository.FindLinesAsync(new(From, To), db.Company.CompanyId, tx, None))
            .Where(l => data.Documents.Contains(l.InvoiceId)).ToList();
        var rows = SalesTaxReport.Build(lines, null, null, "USD", Rounder);

        lines.Should().NotContain(l => l.InvoiceId == data.Void || l.InvoiceId == data.Earlier);
        rows.Select(r => (r.StateCode, r.TaxAreaId, r.TaxExemptionCertNo, r.TaxableAmt, r.ExemptAmt, r.TaxAmt)).Should().Equal(
            ("CA", null, "R-100", 0m, 400m, 0m),
            ("CA", data.La, null, 80m, 0m, 7.6m),
            ("NY", data.Ny, null, 300m, 0m, 26.63m));
        rows[1].TaxAreaCode.Should().Be(data.Prefix + "LA");
        rows[1].TaxAreaName.Should().Be("Los Angeles");
    }

    [DatabaseFact, Trait("Id", "SD-UT-982"), Trait("Id", "SD-UC-049-T03"), Trait("Rule", "SD-BR-982")]
    public async Task ThePeriod_TheState_AndTheCompany_LimitTheLines()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var earlier = (await Repository.FindLinesAsync(new(From.AddDays(-1), From.AddDays(-1)), db.Company.CompanyId, tx, None))
            .Where(l => data.Documents.Contains(l.InvoiceId) || l.InvoiceId == data.Earlier).ToList();
        var ny = SalesTaxReport.Build(
            (await Repository.FindLinesAsync(new(From, To), db.Company.CompanyId, tx, None)).Where(l => data.Documents.Contains(l.InvoiceId)),
            "NY", null, "USD", Rounder);
        var other = await Repository.FindLinesAsync(new(From, To), db.Company.CompanyId + 1_000_000, tx, None);

        earlier.Select(l => (l.InvoiceId, l.SupplyAmt)).Should().Equal((data.Earlier, 70m));
        ny.Select(r => r.TaxAreaId).Should().Equal(data.Ny);
        other.Should().BeEmpty();
        (await Repository.FindTaxAreaNameAsync(data.La, db.Company.CompanyId, tx, None)).Should().Be(data.Prefix + "LA Los Angeles");
        (await Repository.FindTaxAreaNameAsync(data.La, db.Company.CompanyId + 1_000_000, tx, None)).Should().BeNull();
    }

    private sealed record Seeded(string Prefix, long La, long Ny, long[] Documents, long Void, long Earlier);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "STX" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var c = tx.Connection!;
        await c.ExecuteAsync(StarKeys.Ensure("SELECT id FROM bc_warehouse WHERE is_default", "SELECT NULL::bigint"), transaction: tx);
        var customer = await c.QuerySingleAsync<long>(
            "INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix, 't', 't') RETURNING id", new { prefix }, tx);
        var la = await AreaAsync(tx, prefix + "LA", "Los Angeles", "CA");
        var ny = await AreaAsync(tx, prefix + "NY", "New York City", "NY");
        var taxLa = await TaxCodeAsync(tx, prefix + "LA", "SALES_TAX", 9.5m, la);
        var taxNy = await TaxCodeAsync(tx, prefix + "NY", "SALES_TAX", 8.875m, ny);
        var exempt = await TaxCodeAsync(tx, prefix + "EX", "SALES_TAX_EXEMPT", 0m, null);
        var none = await TaxCodeAsync(tx, prefix + "NO", "NONE", 0m, null);

        var invoice = await DocumentAsync(tx, customer, "IV", "OP", From.AddDays(4), "CA", null);
        await LineAsync(tx, invoice, 1, taxLa, 100m, 9.5m);
        await LineAsync(tx, invoice, 2, none, 10m, 0m);
        var memo = await DocumentAsync(tx, customer, "CM", "OP", From.AddDays(9), "CA", null);
        await LineAsync(tx, memo, 1, taxLa, -20m, -1.9m);
        var voided = await DocumentAsync(tx, customer, "IV", "VO", From.AddDays(11), "CA", null);
        await LineAsync(tx, voided, 1, taxLa, 999m, 94.91m);
        var earlier = await DocumentAsync(tx, customer, "IV", "OP", From.AddDays(-1), "CA", null);
        await LineAsync(tx, earlier, 1, taxLa, 70m, 6.65m);
        var newYork = await DocumentAsync(tx, customer, "IV", "CL", To, "NY", null);
        await LineAsync(tx, newYork, 1, taxNy, 300m, 26.63m);
        var exempted = await DocumentAsync(tx, customer, "IV", "OP", From.AddDays(14), "CA", "R-100");
        await LineAsync(tx, exempted, 1, exempt, 400m, 0m);
        return new Seeded(prefix, la, ny, [invoice, memo, voided, newYork, exempted], voided, earlier);
    }

    private static Task<long> AreaAsync(IDbTransaction tx, string code, string name, string state) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_tax_area (tax_area_code, tax_area_name, state_code, created_by, updated_by)
            VALUES (@code, @name, @state, 't', 't') RETURNING id
            """,
            new { code, name, state }, tx);

    private static Task<long> TaxCodeAsync(IDbTransaction tx, string code, string kind, decimal rate, long? area) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_tax_code (tax_code, tax_kind, rate, tax_area_id, created_by, updated_by)
            VALUES (@code, @kind, @rate, @area, 't', 't') RETURNING id
            """,
            new { code, kind, rate, area }, tx);

    // A document in USD at rate 1 of the default warehouse and business place
    private static Task<long> DocumentAsync(
        IDbTransaction tx, long customer, string type, string status, DateOnly dnDt, string shipState, string? certNo) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, type, status, ship_state, tax_exemption_cert_no, currency_code,
                                          exchange_rate, warehouse_id, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @dnDt, @type, @status, @shipState, @certNo, 'USD', 1,
                   (SELECT id FROM bc_warehouse WHERE is_default ORDER BY id LIMIT 1), id, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { no = type + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), customer, dnDt, type, status, shipState, certNo }, tx);

    // A line without an item (a description line), so it needs no Lot
    private static Task<int> LineAsync(IDbTransaction tx, long invoice, int seq, long taxCode, decimal supply, decimal tax) =>
        tx.Connection!.ExecuteAsync(
            $"""
            INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, dn_qty, dn_prc, dn_amt, supply_amt, tax_amt, tax_code_id, warehouse_id,
                                               location_id, created_by, updated_by)
            SELECT @invoice, @seq, 1, @supply, @supply, @supply, @tax, @taxCode, w.id, {StarKeys.Location("w.id")}, 't', 't'
            FROM (SELECT id FROM bc_warehouse WHERE is_default ORDER BY id LIMIT 1) w
            """,
            new { invoice, seq, supply, tax, taxCode }, tx);
}
