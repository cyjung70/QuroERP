using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm.Reports;

/// <summary>
/// Vendor center reads on real PostgreSQL (MM-UC-026, TASK-MM-038). Each test writes its own vendors with supplier invoices in one
/// transaction that is rolled back, then reads them with the repository and the rules the service uses. The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class VendorCenterRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    private IVendorCenterRepository Repository => db.Get<IVendorCenterRepository>();

    // Vendor A (in use): an invoice of 500 with 200 paid, a Debit Memo of −40, a void invoice and a paid invoice; vendor B (in
    // use): nothing; vendor C (not used): an invoice of 75
    [DatabaseFact, Trait("Id", "MM-UT-977"), Trait("Id", "MM-UT-971"), Trait("Id", "MM-UC-026-T01"), Trait("Rule", "MM-BR-977")]
    public async Task AmtDue_IsTheSumOfTheBalances_WithTheDebitMemo_AndWithoutVoidInvoices()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = await RowsAsync(tx, new(data.Prefix, null));

        rows.Select(r => (r.VName, r.CurrencyCode, r.AmtDue)).Should().Equal(
            (data.Prefix + " A", "USD", 260m), (data.Prefix + " B", "USD", 0m), (data.Prefix + " C", "USD", 75m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-026-T02"), Trait("Rule", "MM-BR-977")]
    public async Task TheUseFlag_LimitsTheVendors()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        (await RowsAsync(tx, new(data.Prefix, "Y"))).Select(r => r.VName).Should().Equal(data.Prefix + " A", data.Prefix + " B");
        (await RowsAsync(tx, new(data.Prefix, "N"))).Select(r => r.VName).Should().Equal(data.Prefix + " C");
    }

    [DatabaseFact, Trait("Id", "MM-UC-026-T03"), Trait("Rule", "MM-BR-977")]
    public async Task TheStartOfTheName_AnyCase_AndTheCompany_LimitTheVendors()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var byStart = await Repository.FindVendorsAsync(new(data.Prefix.ToLowerInvariant() + " c", null), db.Company.CompanyId, tx, None);
        var inside = await Repository.FindVendorsAsync(new(data.Prefix[1..], null), db.Company.CompanyId, tx, None);
        var other = await Repository.FindVendorsAsync(new(data.Prefix, null), db.Company.CompanyId + 1_000_000, tx, None);

        byStart.Select(v => v.VName).Should().Equal(data.Prefix + " C");
        inside.Should().BeEmpty();
        other.Should().BeEmpty();
    }

    private async Task<IReadOnlyList<VendorCenterRow>> RowsAsync(IDbTransaction tx, VendorCenterFilter filter) =>
        VendorCenterReport.Rows(
            await Repository.FindVendorsAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindInvoicesAsync(filter, db.Company.CompanyId, tx, None), "USD");

    private sealed record Seeded(string Prefix);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "VC" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var a = await VendorAsync(tx, prefix + " A", "Y");
        await VendorAsync(tx, prefix + " B", "Y");
        var c = await VendorAsync(tx, prefix + " C", "N");

        // bal_amt is the current balance (MM-BR-755); status follows it (MM-BR-761)
        await InvoiceAsync(tx, a, "INV", "PA", 500m, 300m);
        await InvoiceAsync(tx, a, "DM", "OP", -40m, -40m);
        await InvoiceAsync(tx, a, "INV", "VO", 900m, 900m);
        await InvoiceAsync(tx, a, "INV", "CL", 80m, 0m);
        await InvoiceAsync(tx, c, "INV", "OP", 75m, 75m);
        return new Seeded(prefix);
    }

    private static Task<long> VendorAsync(IDbTransaction tx, string name, string validFlag) =>
        tx.Connection!.QuerySingleAsync<long>(
            "INSERT INTO bc_vendor (v_name, valid_flag, currency_code, created_by, updated_by) VALUES (@name, @validFlag, 'USD', 't', 't') RETURNING id",
            new { name, validFlag }, tx);

    private static Task<long> InvoiceAsync(IDbTransaction tx, long vendor, string type, string status, decimal total, decimal balance) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO mm_supplier_invoice (invoice_no, type, vendor_id, business_place_id, ref_no, invoice_dt, due_dt, currency_code,
                                             exchange_rate, supply_amt, tot_amt, tot_base_amt, cls_amt, bal_amt, status, created_by, updated_by)
            SELECT 'VI' || @key, @type, @vendor, id, 'R' || @key, DATE '2026-11-05', DATE '2026-12-05', 'USD', 1, @total, @total, @total,
                   @total - @balance, @balance, @status, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { key = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), type, vendor, status, total, balance }, tx);
}
