using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.Reports;

/// <summary>
/// Customer center reads on real PostgreSQL (SD-UC-046, TASK-SD-057). Each test writes its own customers with invoices and Credit
/// Memos in one transaction that is rolled back, then reads them with the repository and the rules the service uses. The base
/// currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class CustomerCenterRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Today = new(2026, 12, 5);

    private ICustomerCenterRepository Repository => db.Get<ICustomerCenterRepository>();

    // Customer A: an invoice with 240 open, a Credit Memo with −40 open, a void invoice and a paid one; B: nothing; C (not used): 75
    [DatabaseFact, Trait("Id", "SD-UT-308"), Trait("Id", "SD-UT-812"), Trait("Id", "SD-UC-046-T01"), Trait("Rule", "SD-BR-308")]
    public async Task AmtDue_IsTheCustomersArBalance_AsTheCustomerMasterShowsIt()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = await RowsAsync(tx, Filter(data.Prefix));

        rows.Select(r => (r.Customer.CName, r.AmtDue)).Should().Equal(
            (data.Prefix + " A", 200m), (data.Prefix + " B", 0m), (data.Prefix + " C", 75m));
        var master = await db.Get<ICustomerRepository>().FindAsync(data.A, forUpdate: false, db.Company.CompanyId, tx, None);
        master!.BalAmt.Should().Be(rows[0].AmtDue);
        rows[0].Customer.Should().Be(new CustomerCenterCustomer(
            data.A, data.Prefix + " A", "USD", "214-555-0100", "214-555-0199", "KIM", "10 ELM ST", "SUITE 5", "DALLAS", "TX", "75001",
            "214-555-0111", "LEE"));
        rows[0].Address.Should().Be("10 ELM ST SUITE 5");
    }

    [DatabaseFact, Trait("Id", "SD-UT-812"), Trait("Id", "SD-UC-046-T02"), Trait("Rule", "SD-BR-812")]
    public async Task ThePhoneAndAddress_MatchAnyPart_AnyCase()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        (await NamesAsync(tx, Filter(data.Prefix) with { Phone = "555-01" })).Should().Equal(data.Prefix + " A");
        // Phone 3 counts too
        (await NamesAsync(tx, Filter(data.Prefix) with { Phone = "777" })).Should().Equal(data.Prefix + " B");
        (await NamesAsync(tx, Filter(data.Prefix) with { Address = "elm" })).Should().Equal(data.Prefix + " A");
        // Address 2 counts too
        (await NamesAsync(tx, Filter(data.Prefix) with { Address = "suite" })).Should().Equal(data.Prefix + " A");
        (await NamesAsync(tx, Filter(data.Prefix) with { Address = "%" })).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "SD-UT-812"), Trait("Rule", "SD-BR-812")]
    public async Task TheNameStart_TheUseFlag_AndTheCompany_LimitTheCustomers()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        (await NamesAsync(tx, Filter(data.Prefix.ToLowerInvariant() + " c"))).Should().Equal(data.Prefix + " C");
        (await NamesAsync(tx, Filter(data.Prefix[1..]))).Should().BeEmpty();
        (await NamesAsync(tx, Filter(data.Prefix) with { Valid = "Y" })).Should().Equal(data.Prefix + " A", data.Prefix + " B");
        (await NamesAsync(tx, Filter(data.Prefix) with { Valid = "N" })).Should().Equal(data.Prefix + " C");
        (await Repository.FindCustomersAsync(Filter(data.Prefix), db.Company.CompanyId + 1_000_000, tx, None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "SD-UT-812"), Trait("Id", "SD-UC-046-T03"), Trait("Rule", "SD-BR-812")]
    public async Task TheRowLimit_GivesTheFirstCustomersByName()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        (await NamesAsync(tx, Filter(data.Prefix) with { Rows = 2 })).Should().Equal(data.Prefix + " A", data.Prefix + " B");
    }

    private static CustomerCenterFilter Filter(string prefix) => new(prefix, null, null, null, 200);

    private async Task<IReadOnlyList<string>> NamesAsync(IDbTransaction tx, CustomerCenterFilter filter) =>
        [.. (await RowsAsync(tx, filter)).Select(r => r.Customer.CName)];

    private async Task<IReadOnlyList<CustomerCenterRow>> RowsAsync(IDbTransaction tx, CustomerCenterFilter filter)
    {
        var customers = await Repository.FindCustomersAsync(filter, db.Company.CompanyId, tx, None);
        var invoices = await Repository.FindInvoicesAsync([.. customers.Select(c => c.CustomerId)], db.Company.CompanyId, tx, None);
        return CustomerCenterReport.Rows(customers, invoices, "USD", filter.Rows);
    }

    private sealed record Seeded(string Prefix, long A);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "CC" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var a = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_customer (c_name, valid_flag, currency_code, phone1, phone2, rep, addr1, addr2, city, state, zip_code, fax_no,
                                     contact, created_by, updated_by)
            VALUES (@name, 'Y', 'USD', '214-555-0100', '214-555-0199', 'KIM', '10 ELM ST', 'SUITE 5', 'DALLAS', 'TX', '75001',
                    '214-555-0111', 'LEE', 't', 't')
            RETURNING id
            """,
            new { name = prefix + " A" }, tx);
        await tx.Connection!.ExecuteAsync(
            """
            INSERT INTO bc_customer (c_name, valid_flag, phone1, phone3, addr1, created_by, updated_by)
            VALUES (@b, 'Y', '972-000-1000', '972-777-0000', '20 OAK AVE', 't', 't')
            """,
            new { b = prefix + " B" }, tx);
        var c = await tx.Connection!.QuerySingleAsync<long>(
            "INSERT INTO bc_customer (c_name, valid_flag, created_by, updated_by) VALUES (@name, 'N', 't', 't') RETURNING id",
            new { name = prefix + " C" }, tx);

        // bal_amt is the current balance (SD-BR-308)
        await InvoiceAsync(tx, a, "IV", "PA", 500m, 240m);
        await InvoiceAsync(tx, a, "CM", "PA", -100m, -40m);
        await InvoiceAsync(tx, a, "IV", "VO", 90m, 90m);
        await InvoiceAsync(tx, a, "IV", "CL", 80m, 0m);
        await InvoiceAsync(tx, c, "IV", "OP", 75m, 75m);
        return new Seeded(prefix, a);
    }

    private static Task<long> InvoiceAsync(IDbTransaction tx, long customer, string type, string status, decimal total, decimal balance) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, due_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                          supply_amt, tot_base_amt, warehouse_id, business_place_id, created_by, updated_by)
            SELECT @no, @customer, @today, @today, @total, @balance, @type, @status, 'USD', 1, @total, @total,
                   (SELECT id FROM bc_warehouse WHERE is_default), id, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { no = "DN" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), customer, today = Today, total, balance, type, status },
            tx);
}
