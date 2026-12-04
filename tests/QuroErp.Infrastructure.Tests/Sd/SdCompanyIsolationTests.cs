using System.Data;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd;

/// <summary>
/// Two companies in one database: each has its own customers, the same customer name may be used in both, a sales order of one
/// company cannot name the other's customer or item (the service answers 422 Common-E-006, as for an id that does not exist),
/// the customer balance adds up the company's own invoices only, and each company numbers its sales orders from 1
/// (TASK-CORE-099, customer.md, sales-order.md, database.md "회사 키"). Every test rolls back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class SdCompanyIsolationTests(AuthSchemaFixture db)
{
    private const string CustomerName = "ISO CUSTOMER";

    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 11, 20);

    [DatabaseFact, Trait("Id", "CORE-099-IT-01"), Trait("Rule", "SD-BR-302")]
    public async Task BothCompanies_UseTheSameCustomerName_ButNotTwiceInOneCompany()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var customers = db.Get<ICustomerRepository>();

        var usCustomer = await InsertCustomerAsync(tx, us, CustomerName);
        (await customers.NameExistsAsync(CustomerName, kr, tx, None)).Should().BeFalse();
        var krCustomer = await InsertCustomerAsync(tx, kr, CustomerName);

        krCustomer.Should().NotBe(usCustomer);
        (await customers.NameExistsAsync(CustomerName, kr, tx, None)).Should().BeTrue();
        var found = await customers.SearchAsync(new CustomerSearch("ISO CUST", null, 0, 50), kr, tx, None);
        found.Items.Should().ContainSingle().Which.Id.Should().Be(krCustomer);
        found.Total.Should().Be(1);
        (await RefusedAsync(tx, () => InsertCustomerAsync(tx, kr, CustomerName))).Should().Be("uq_bc_customer_company_id_c_name");
    }

    [DatabaseFact, Trait("Id", "CORE-099-IT-02")]
    public async Task OneCompany_CannotUseFindChangeOrDeleteTheOthersCustomersItemsOrOrders()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var d = await UsOrderAsync(tx, us);
        var customers = db.Get<ICustomerRepository>();
        var orders = db.Get<ISalesOrderRepository>();
        var customer = (await customers.FindAsync(d.Customer, false, us, tx, None))!;
        var order = (await orders.FindAsync(d.Order, false, us, tx, None))!;

        // A KR order cannot name the US customer or item: both are not found, so the service refuses with Common-E-006
        (await customers.FindAsync(d.Customer, true, kr, tx, None)).Should().BeNull();
        (await orders.FindItemsByIdAsync([d.Item], null, kr, tx, None)).Should().BeEmpty();
        (await orders.FindItemsByKeyAsync(["ISO-SD-ITEM"], false, null, kr, tx, None)).Should().BeEmpty();
        (await orders.FindItemsByIdAsync([d.Item], null, us, tx, None)).Should().ContainSingle();

        // The KR company does not find, change or delete the US customer and order
        (await customers.SearchAsync(new CustomerSearch("ISO", null, 0, 50), kr, tx, None)).Items.Should().BeEmpty();
        (await customers.FindNamesByBusinessRegNoAsync("999-99-99999", null, kr, tx, None)).Should().BeEmpty();
        (await customers.HasDocumentsAsync(d.Customer, kr, tx, None)).Should().BeFalse();
        (await customers.DeleteAsync(d.Customer, customer.UpdatedAt, kr, tx, None)).Should().BeFalse();
        await orders.UpdateCustomerShipToAsync(
            d.Customer, new SalesOrderShipTo("Changed", null, null, null, null, null, null, null, null, null), "t", kr, tx, None);
        (await orders.FindAsync(d.Order, true, kr, tx, None)).Should().BeNull();
        (await orders.FindLinesAsync(d.Order, kr, tx, None)).Should().BeEmpty();
        (await orders.FindPickingAsync(d.Order, kr, tx, None)).Should().BeEmpty();
        (await orders.SearchAsync(new SalesOrderSearchQuery(null, null, null, null, null), 500, kr, tx, None))
            .Should().NotContain(o => o.Id == d.Order);
        (await orders.DeleteAsync(d.Order, order.UpdatedAt, kr, tx, None)).Should().BeFalse();

        // The US rows are as they were
        (await customers.FindAsync(d.Customer, false, us, tx, None))!.Fields.ShipName.Should().Be(CustomerName);
        (await customers.HasDocumentsAsync(d.Customer, us, tx, None)).Should().BeTrue();
        (await orders.FindAsync(d.Order, false, us, tx, None)).Should().NotBeNull();
        (await orders.FindLinesAsync(d.Order, us, tx, None)).Should().ContainSingle();
    }

    [DatabaseFact, Trait("Id", "CORE-099-IT-03"), Trait("Rule", "SD-BR-308")]
    public async Task CustomerBalance_AddsUpTheCompanysOwnInvoicesOnly()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var d = await UsOrderAsync(tx, us);

        // An invoice of each company names the US customer; only the US one counts for the US customer
        await InvoiceAsync(tx, us, d.Customer, "ISO-INV-US", 100m);
        await InvoiceAsync(tx, kr, d.Customer, "ISO-INV-KR", 40m);

        (await db.Get<ICustomerRepository>().FindAsync(d.Customer, false, us, tx, None))!.BalAmt.Should().Be(100m);
    }

    [DatabaseFact, Trait("Id", "CORE-099-IT-04")]
    public async Task BothCompanies_NumberTheirSalesOrdersOfAMonthFromOne()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var month = new DateOnly(2031, 5, 15);
        var usNumbers = new DocumentNumberService(db.Get<IDocumentNumberRepository>(), new FixedCompany(us));
        var krNumbers = new DocumentNumberService(db.Get<IDocumentNumberRepository>(), new FixedCompany(kr));

        var usFirst = await usNumbers.NextAsync(DocumentNumberFormat.SalesOrder, month, "t", tx, None);
        var krFirst = await krNumbers.NextAsync(DocumentNumberFormat.SalesOrder, month, "t", tx, None);
        var usSecond = await usNumbers.NextAsync(DocumentNumberFormat.SalesOrder, month, "t", tx, None);
        var krSecond = await krNumbers.NextAsync(DocumentNumberFormat.SalesOrder, month, "t", tx, None);

        krFirst.Should().Be(usFirst).And.EndWith("1");
        krSecond.Should().Be(usSecond).And.NotBe(usFirst);
    }

    private sealed record UsOrder(long Customer, long Item, long Order);

    // A US customer, an item and a sales order of the customer with one line
    private static async Task<UsOrder> UsOrderAsync(IDbTransaction tx, long us)
    {
        var customer = await InsertCustomerAsync(tx, us, CustomerName);
        return await tx.Connection!.QuerySingleAsync<UsOrder>(
            """
            WITH i AS (INSERT INTO bc_item (company_id, item_cd, item_name, type, created_by, updated_by)
                       VALUES (@us, 'ISO-SD-ITEM', 'Bolt', 'INVENTORY', 't', 't') RETURNING id),
                 t AS (SELECT id FROM bc_tax_code WHERE company_id = @us AND tax_code = 'NONE'),
                 b AS (SELECT id FROM bc_business_place WHERE company_id = @us AND is_default),
                 o AS (INSERT INTO sd_sales_order (company_id, so_no, status, customer_id, so_dt, currency_code, exchange_rate, billing_flow,
                                                   business_place_id, created_by, updated_by)
                       SELECT @us, 'ISO-SO-1', 'SO', @customer, @Day, 'USD', 1, 'SHIP_THEN_BILL', b.id, 't', 't' FROM b RETURNING id),
                 l AS (INSERT INTO sd_sales_order_line (company_id, sales_order_id, seq, item_id, so_qty, so_prc, so_amt, tax_code_id,
                                                        dn_qty, created_by, updated_by)
                       SELECT @us, o.id, 1, i.id, 2, 5, 10, t.id, 0, 't', 't' FROM o, i, t)
            SELECT @customer AS customer, (SELECT id FROM i) AS item, (SELECT id FROM o) AS "order"
            """,
            new { us, customer, Day },
            tx);
    }

    private static Task<long> InsertCustomerAsync(IDbTransaction tx, long companyId, string name) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_customer (company_id, c_name, ship_name, business_reg_no, created_by, updated_by)
            VALUES (@CompanyId, @Name, @Name, '999-99-99999', 't', 't') RETURNING id
            """,
            new { CompanyId = companyId, Name = name },
            tx);

    private static Task<int> InvoiceAsync(IDbTransaction tx, long companyId, long customerId, string invoiceNo, decimal balance) =>
        tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_sales_invoice (company_id, dn_no, customer_id, dn_dt, warehouse_id, currency_code, exchange_rate, business_place_id,
                                          bal_amt, created_by, updated_by)
            SELECT @CompanyId, @InvoiceNo, @CustomerId, @Day, w.id, 'USD', 1, b.id, @Balance, 't', 't'
            FROM bc_warehouse w, bc_business_place b
            WHERE w.company_id = @CompanyId AND w.is_default AND b.company_id = @CompanyId AND b.is_default
            """,
            new { CompanyId = companyId, CustomerId = customerId, InvoiceNo = invoiceNo, Balance = balance, Day },
            tx);

    // The fixture company and a second one with its basic data; the transaction rolls both back
    private async Task<(long Us, long Kr)> TwoCompaniesAsync(IDbTransaction tx)
    {
        var kr = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('ISO-KR', 'Isolation KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);
        await tx.Connection!.ExecuteAsync("SELECT sys_create_company_basic_data(@kr)", new { kr }, tx);
        return (db.Company.CompanyId, kr);
    }

    // Runs a write that a unique key refuses inside a savepoint, so the test transaction goes on
    private static async Task<string?> RefusedAsync(IDbTransaction tx, Func<Task> write)
    {
        await tx.Connection!.ExecuteAsync("SAVEPOINT refused", transaction: tx);
        try
        {
            await write();
            return null;
        }
        catch (PostgresException e)
        {
            return e.ConstraintName;
        }
        finally
        {
            await tx.Connection!.ExecuteAsync("ROLLBACK TO SAVEPOINT refused", transaction: tx);
        }
    }

    private sealed class FixedCompany(long companyId) : ICompanyContext
    {
        public long CompanyId { get; } = companyId;
    }
}
