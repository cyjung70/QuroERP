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
/// Customer transaction reads on real PostgreSQL (SD-UC-040, TASK-SD-049). Each test writes its own customers with a sales order,
/// invoices, a Credit Memo, a receipt and Credit Memo applications in one transaction that is rolled back, then reads them with the
/// repository and the rules the service uses.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class CustomerTransactionRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly From = new(2026, 11, 1);
    private static readonly DateOnly To = new(2026, 11, 30);

    private ICustomerTransactionRepository Repository => db.Get<ICustomerTransactionRepository>();

    [DatabaseFact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T01"), Trait("Rule", "SD-BR-808")]
    public async Task TheFourTypes_AreRead_ByDate_AVoidInvoiceAsZero_WithoutOtherCustomers()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = CustomerTransactionReport.Order(await Repository.FindAsync(new(data.Customer, From, To), db.Company.CompanyId, tx, None));

        rows.Select(r => (r.TransType, r.TransNo, r.TransDt, r.SoAmt, r.InvoiceAmt, r.PaymentAmt, r.BalAmt)).Should().Equal(
            ("SO", data.Prefix + "SO", From, 1000m, null, null, null),
            ("IV", data.Prefix + "IV", new DateOnly(2026, 11, 5), null, 1000m, null, 600m),
            ("IV", data.Prefix + "IVV", new DateOnly(2026, 11, 6), null, 0m, null, 0m),
            ("CM", data.Prefix + "CM", new DateOnly(2026, 11, 10), null, -100m, null, 0m),
            ("CR", data.Prefix + "CR", To, null, null, 300m, null));
        rows.Select(r => r.TransType).Distinct().Should().BeEquivalentTo(CustomerTransactionType.All);
        (await Repository.FindCustomerNameAsync(data.Customer, db.Company.CompanyId, tx, None)).Should().Be(data.Prefix + "A");
    }

    [DatabaseFact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T02"), Trait("Rule", "SD-BR-808")]
    public async Task AReceipt_HasItsDiscount_AndTheCreditAppliedFromTheReceiptScreenToItsInvoices()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = await Repository.FindAsync(new(data.Customer, From, To), db.Company.CompanyId, tx, None);

        rows.Should().ContainSingle(r => r.TransType == "CR").Which.Should()
            .Match<CustomerTransaction>(r => r.PaymentAmt == 300m && r.DcAmt == 20m && r.ApplyCreditAmt == 60m);
        rows.Where(r => r.TransType != "CR").Should().OnlyContain(r => r.ApplyCreditAmt == null && r.DcAmt == null);
    }

    [DatabaseFact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T03"), Trait("Rule", "SD-BR-808")]
    public async Task ThePeriodBoundaries_AreIncluded_AndTheDaysAround_AreNot()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var inside = await Repository.FindAsync(new(data.Customer, From, To), db.Company.CompanyId, tx, None);
        var narrow = await Repository.FindAsync(new(data.Customer, From.AddDays(1), To.AddDays(-1)), db.Company.CompanyId, tx, None);

        inside.Select(r => r.TransNo).Should().NotContain([data.Prefix + "SO0", data.Prefix + "CR1"])
            .And.Contain([data.Prefix + "SO", data.Prefix + "CR"]);
        narrow.Select(r => r.TransNo).Should().NotContain([data.Prefix + "SO", data.Prefix + "CR"]);
    }

    [DatabaseFact, Trait("Id", "SD-UT-808")]
    public async Task AnotherCompany_ReadsNothing_AndHasNoSuchCustomer()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);
        var other = db.Company.CompanyId + 1_000_000;

        (await Repository.FindAsync(new(data.Customer, From, To), other, tx, None)).Should().BeEmpty();
        (await Repository.FindCustomerNameAsync(data.Customer, other, tx, None)).Should().BeNull();
    }

    private sealed record Seeded(string Prefix, long Customer);

    // Customer A: a sales order on the first day and one the day before; an invoice of 1000 (balance 600 after the lines below), a
    // void invoice and a Credit Memo of −100 fully applied; a receipt on the last day of 300 + 20 discount on the invoice, with 60
    // of the Credit Memo applied to the invoice from the receipt screen (C) and 40 from the invoice screen (I); a receipt the day
    // after. Customer B has a sales order in the period.
    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "CT" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var (customer, other) = await tx.Connection!.QuerySingleAsync<(long, long)>(
            """
            WITH a AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'A', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'B', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b)
            """,
            new { prefix }, tx);

        await SalesOrderAsync(tx, customer, prefix + "SO", From, 1000m);
        await SalesOrderAsync(tx, customer, prefix + "SO0", From.AddDays(-1), 10m);
        await SalesOrderAsync(tx, other, prefix + "SOB", From.AddDays(2), 30m);
        var invoice = await InvoiceAsync(tx, customer, prefix + "IV", "IV", "PA", new(2026, 11, 5), 1000m, 600m);
        await InvoiceAsync(tx, customer, prefix + "IVV", "IV", "VO", new(2026, 11, 6), 0m, 0m);
        var memo = await InvoiceAsync(tx, customer, prefix + "CM", "CM", "CL", new(2026, 11, 10), -100m, 0m);
        await ReceiptAsync(tx, customer, invoice, prefix + "CR", To, 300m, 20m);
        await ReceiptAsync(tx, customer, invoice, prefix + "CR1", To.AddDays(1), 5m, 0m);
        await ApplyAsync(tx, invoice, memo, "C", To, 60m);
        await ApplyAsync(tx, invoice, memo, "I", To, 40m);
        return new Seeded(prefix, customer);
    }

    private static Task<int> SalesOrderAsync(IDbTransaction tx, long customer, string no, DateOnly day, decimal total) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_sales_order (so_no, status, customer_id, so_dt, tot_so_amt, currency_code, exchange_rate, business_place_id,
                                        created_by, updated_by)
            SELECT @no, 'SO', @customer, @day, @total, 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
            """,
            new { no, customer, day, total }, tx);

    private static Task<long> InvoiceAsync(
        IDbTransaction tx, long customer, string no, string type, string status, DateOnly day, decimal total, decimal balance) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, due_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                          supply_amt, tot_base_amt, warehouse_id, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @day, @day, @total, @balance, @type, @status, 'USD', 1, @total, @total,
                   (SELECT id FROM bc_warehouse WHERE is_default), id, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { no, customer, day, total, balance, type, status }, tx);

    // A receipt of one line on the invoice
    private static async Task ReceiptAsync(
        IDbTransaction tx, long customer, long invoice, string no, DateOnly day, decimal amount, decimal discount)
    {
        var receipt = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_ar_receipt (cls_ar_no, customer_id, total_amt, dc_amt, receive_amt, cls_dt, pay_method, currency_code, exchange_rate,
                                       business_place_id, created_by, updated_by)
            SELECT @no, @customer, @amount, @discount, @amount, @day, 'CHECK', 'USD', 1, id, 't', 't'
            FROM bc_business_place WHERE is_default RETURNING id
            """,
            new { no, customer, amount, discount, day }, tx);
        await tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_ar_clear (ar_receipt_id, seq, sales_invoice_id, cls_dt, cls_amt, dc_amt, created_by, updated_by)
            VALUES (@receipt, 1, @invoice, @day, @amount, @discount, 't', 't')
            """,
            new { receipt, invoice, day, amount, discount }, tx);
    }

    private static Task<int> ApplyAsync(IDbTransaction tx, long invoice, long memo, string path, DateOnly day, decimal amount) =>
        tx.Connection!.ExecuteAsync(
            """
            WITH x AS (INSERT INTO sd_cm_apply (sales_invoice_id, total_amt, cls_dt, apply_flag, created_by, updated_by)
                       VALUES (@invoice, @amount, @day, @path, 't', 't') RETURNING id)
            INSERT INTO sd_cm_clear (cm_apply_id, credit_memo_id, cls_dt, cls_amt, credit_amt, created_by, updated_by)
            SELECT id, @memo, @day, @amount, 100, 't', 't' FROM x
            """,
            new { invoice, memo, path, day, amount }, tx);
}
