using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.Reports;

/// <summary>
/// Customer payment list reads on real PostgreSQL (SD-UC-037, TASK-SD-046). Each test writes its own customers with AR receipts in
/// one transaction that is rolled back, then reads them with the repository and the rules the service uses.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class CustomerPaymentRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly From = new(2031, 3, 1);
    private static readonly DateOnly To = new(2031, 3, 31);

    private ICustomerPaymentRepository Repository => db.Get<ICustomerPaymentRepository>();

    // Customer A: receipts on the first and last day of the period, one the day before and one the day after; customer B: one in
    // the period. Every receipt carries its own method, reference and memo.
    [DatabaseFact, Trait("Id", "SD-UT-806"), Trait("Id", "SD-UC-037-T01"), Trait("Rule", "SD-BR-806")]
    public async Task Payments_IncludeBothEndsOfThePeriod_AndKeepMethodReferenceAndMemoApart()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var mine = Mine(await Repository.FindPaymentsAsync(new(From, To, null), db.Company.CompanyId, tx, None), data);

        mine.Select(p => (p.CustomerName, p.ClsDt, p.PayMethod, p.RefNo, p.Remarks, p.TotalAmt)).Should().Equal(
            (data.Prefix + "A", From, "CHECK", "R1", "first", 100m),
            (data.Prefix + "A", To, "CASH", null, null, 40m),
            (data.Prefix + "b", From.AddDays(9), "COD CHECK", "R3", null, 7.25m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-806"), Trait("Id", "SD-UC-037-T02"), Trait("Rule", "SD-BR-806")]
    public async Task TheCustomerName_MatchesItsStart_WhateverTheCase()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var byStart = await Repository.FindPaymentsAsync(new(From, To, (data.Prefix + "b").ToUpperInvariant()), db.Company.CompanyId, tx, None);
        var byMiddle = await Repository.FindPaymentsAsync(new(From, To, data.Prefix[2..]), db.Company.CompanyId, tx, None);

        byStart.Should().ContainSingle().Which.CustomerName.Should().Be(data.Prefix + "b");
        Mine(byMiddle, data).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "SD-UT-806"), Trait("Id", "SD-UC-037-T03"), Trait("Rule", "SD-BR-806")]
    public async Task TheTotals_AreTheReceiptHeaderTotals_AndTheReadsAreTheCompanysOnly()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var mine = Mine(await Repository.FindPaymentsAsync(new(From, To, null), db.Company.CompanyId, tx, None), data);
        var headers = await tx.Connection!.QuerySingleAsync<decimal>(
            "SELECT sum(total_amt) FROM sd_ar_receipt WHERE customer_id IN (@A, @B) AND cls_dt BETWEEN @From AND @To",
            new { data.A, data.B, From, To }, tx);
        var other = await Repository.FindPaymentsAsync(new(From, To, null), db.Company.CompanyId + 1_000_000, tx, None);

        CustomerPaymentReport.Lines(mine).CurrencyTotals.Should().Equal(new CustomerPaymentTotal("USD", headers));
        headers.Should().Be(147.25m);
        other.Should().BeEmpty();
    }

    private static List<CustomerPayment> Mine(IEnumerable<CustomerPayment> payments, Seeded data) =>
        [.. CustomerPaymentReport.Lines(payments.Where(p => p.CustomerId == data.A || p.CustomerId == data.B)).Rows];

    private sealed record Seeded(string Prefix, long A, long B);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "CPY" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var (a, b) = await tx.Connection!.QuerySingleAsync<(long A, long B)>(
            """
            WITH a AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'A', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'b', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b)
            """,
            new { prefix }, tx);

        // The receipt numbers follow the order written, so the list order is known
        await ReceiptAsync(tx, prefix + "-1", a, From.AddDays(-1), "CHECK", "R0", null, 11m);
        await ReceiptAsync(tx, prefix + "-2", a, From, "CHECK", "R1", "first", 100m);
        await ReceiptAsync(tx, prefix + "-3", a, To, "CASH", null, null, 40m);
        await ReceiptAsync(tx, prefix + "-4", a, To.AddDays(1), "CHECK", "R9", null, 13m);
        await ReceiptAsync(tx, prefix + "-5", b, From.AddDays(9), "COD CHECK", "R3", null, 7.25m);
        return new Seeded(prefix, a, b);
    }

    private static Task<int> ReceiptAsync(
        IDbTransaction tx, string no, long customer, DateOnly clsDt, string payMethod, string? refNo, string? remarks, decimal total) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_ar_receipt (cls_ar_no, customer_id, total_amt, cls_dt, pay_method, ref_no, remarks, receive_amt, currency_code,
                                       exchange_rate, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @total, @clsDt, @payMethod, @refNo, @remarks, @total, 'USD', 1, id, 't', 't'
            FROM bc_business_place WHERE is_default
            """,
            new { no, customer, total, clsDt, payMethod, refNo, remarks },
            tx);
}
