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
/// Credit Memo reason reads on real PostgreSQL (SD-UC-010, TASK-SD-015). Each test writes its own customers, under a new name
/// prefix, with Credit Memos and an invoice in one transaction that is rolled back, then reads them with the repository and the
/// rule the service uses. The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class CreditMemoReasonRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2)]);

    private ICreditMemoReasonRepository Repository => db.Get<ICreditMemoReasonRepository>();

    // Customer A: two Credit Memos of the period (Broken and Wrong Order, supply −100 with tax −10; Broken, −50), one void and one
    // before the period, and an invoice. Customer B: one Credit Memo (Exchange, −30). Customer XA… does not match the prefix.
    [DatabaseFact, Trait("Id", "SD-UT-964"), Trait("Id", "SD-UT-981"), Trait("Rule", "SD-BR-964")]
    public async Task Summary_CountsTheCreditMemosOfThePeriod_NotVoidOrInvoices_WithTheSupplyAmountPositive()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = CreditMemoReasonReport.Summarize(
            await Repository.FindMemosAsync(new(Today.AddDays(-60), Today, data.Prefix), db.Company.CompanyId, tx, None), "USD", Rounder);

        rows.Select(r => (r.CustomerId, r.CmAmt)).Should().Equal((data.A, 150m), (data.B, 30m));
        rows[0].ReasonCounts.Should().Equal(2, 0, 0, 1, 0, 0, 0, 0);
        rows[1].ReasonCounts.Should().Equal(0, 0, 0, 0, 0, 0, 0, 1);
    }

    [DatabaseFact, Trait("Id", "SD-UT-964"), Trait("Rule", "SD-BR-964")]
    public async Task TheNamePrefix_ThePeriod_AndTheCompany_LimitTheCreditMemos()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var onlyA = await Repository.FindMemosAsync(new(Today.AddDays(-60), Today, data.Prefix + "A"), db.Company.CompanyId, tx, None);
        var older = await Repository.FindMemosAsync(new(Today.AddDays(-120), Today.AddDays(-90), data.Prefix), db.Company.CompanyId, tx, None);
        var otherCompany = await Repository.FindMemosAsync(
            new(Today.AddDays(-120), Today, data.Prefix), db.Company.CompanyId + 1_000_000, tx, None);

        onlyA.Select(m => m.CustomerId).Distinct().Should().Equal(data.A);
        older.Should().ContainSingle().Which.SupplyAmt.Should().Be(-5m);
        otherCompany.Should().BeEmpty();
    }

    private sealed record Seeded(string Prefix, long A, long B);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "CMR" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long A, long B, long C)>(
            """
            WITH a AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'A', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'B', 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES ('X' || @prefix, 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b), (SELECT id FROM c)
            """,
            new { prefix }, tx);

        await DocumentAsync(tx, ids.A, "CM", "OP", Today.AddDays(-3), -100m, -110m, 1, 4);
        await DocumentAsync(tx, ids.A, "CM", "CL", Today, -50m, -50m, 1);
        await DocumentAsync(tx, ids.A, "CM", "VO", Today, -70m, -70m, 2);
        await DocumentAsync(tx, ids.A, "CM", "OP", Today.AddDays(-100), -5m, -5m, 3);
        await DocumentAsync(tx, ids.A, "IV", "OP", Today, 500m, 500m);
        await DocumentAsync(tx, ids.B, "CM", "OP", Today, -30m, -30m, 8);
        await DocumentAsync(tx, ids.C, "CM", "OP", Today, -40m, -40m, 1);
        return new Seeded(prefix, ids.A, ids.B);
    }

    // A document in USD at rate 1 with the given reason checks (1 to 8, SD-BR-208)
    private static Task<int> DocumentAsync(
        IDbTransaction tx, long customer, string type, string status, DateOnly dnDt, decimal supply, decimal total, params int[] reasons) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                          supply_amt, tax_amt, tot_base_amt, warehouse_id, business_place_id, cm_reason01, cm_reason02,
                                          cm_reason03, cm_reason04, cm_reason05, cm_reason06, cm_reason07, cm_reason08, created_by, updated_by)
            SELECT @no, @customer, @dnDt, @total, @total, @type, @status, 'USD', 1, @supply, @total - @supply, @total,
                   (SELECT id FROM bc_warehouse WHERE is_default ORDER BY id LIMIT 1), id, @r1, @r2, @r3, @r4, @r5, @r6, @r7, @r8, 't', 't'
            FROM bc_business_place WHERE is_default
            """,
            new
            {
                no = type + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                customer,
                dnDt,
                total,
                type,
                status,
                supply,
                r1 = reasons.Contains(1),
                r2 = reasons.Contains(2),
                r3 = reasons.Contains(3),
                r4 = reasons.Contains(4),
                r5 = reasons.Contains(5),
                r6 = reasons.Contains(6),
                r7 = reasons.Contains(7),
                r8 = reasons.Contains(8),
            },
            tx);
}
