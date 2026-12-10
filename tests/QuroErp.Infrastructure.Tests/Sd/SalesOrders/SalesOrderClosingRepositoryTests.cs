using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.SalesOrders;

/// <summary>
/// Sales order closing SQL on real PostgreSQL (SD-UC-005, TASK-SD-009). Each test writes its own customer and orders, dated in
/// 1999 so no other test's orders fall in the period, in one transaction that is rolled back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class SalesOrderClosingRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly From = new(1999, 11, 1);
    private static readonly DateOnly To = new(1999, 11, 30);

    private ISalesOrderClosingRepository Repository => db.Get<ISalesOrderClosingRepository>();

    private long CompanyId => db.Company.CompanyId;

    [DatabaseFact, Trait("Id", "SD-UT-013"), Trait("Rule", "SD-BR-013")]
    public async Task CloseOrders_SetsTheOrdersDatedInThePeriodToCl_AndTheClosingIsListedLatestFirst()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var customer = await CustomerAsync(tx);
        var entered = await OrderAsync(tx, customer, "SO", From);
        var released = await OrderAsync(tx, customer, "RE", To);
        var closed = await OrderAsync(tx, customer, "CL", To);
        var before = await OrderAsync(tx, customer, "SO", From.AddDays(-1));
        var after = await OrderAsync(tx, customer, "SO", To.AddDays(1));

        var count = await Repository.CloseOrdersAsync(From, To, "lee", CompanyId, tx, None);
        var october = await Repository.InsertAsync(null, From.AddDays(-1), "kim", CompanyId, tx, None);
        var november = await Repository.InsertAsync(From, To, "kim", CompanyId, tx, None);
        var list = await Repository.ListAsync(CompanyId, tx, None);

        count.Should().Be(2);
        (await StatusesAsync(tx, entered, released, closed, before, after)).Should().Equal("CL", "CL", "CL", "SO", "SO");
        (await UpdatedByAsync(tx, entered)).Should().Be("lee");
        list.Select(c => (c.Id, c.FromDt, c.CloseDt, c.CreatedBy))
            .Should().Equal((november, (DateOnly?)From, To, "kim"), (october, null, From.AddDays(-1), "kim"));
    }

    [DatabaseFact, Trait("Id", "SD-UT-014"), Trait("Rule", "SD-BR-014")]
    public async Task ClosedOrderLines_GiveTheShippedQty_AndSetStatuses_ReopensThem()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var customer = await CustomerAsync(tx);
        var unshipped = await OrderAsync(tx, customer, "SO", From, (10m, 0m));
        var partial = await OrderAsync(tx, customer, "RE", From, (10m, 4m), (5m, 0m));
        var noLines = await OrderAsync(tx, customer, "SO", To);
        await Repository.CloseOrdersAsync(From, To, "kim", CompanyId, tx, None);

        var lines = await Repository.FindClosedOrderLinesAsync(From, To, CompanyId, tx, None);
        var reopened = lines.GroupBy(l => l.SalesOrderId)
            .Select(g => (g.Key, SalesOrderClosing.ReopenedStatus(g.Select(l => (l.SoQty, l.ShipQty))))).ToList();
        await Repository.SetStatusesAsync(reopened, "lee", CompanyId, tx, None);

        lines.Select(l => (l.SalesOrderId, l.SoQty, l.ShipQty))
            .Should().Equal((unshipped, 10m, 0m), (partial, 10m, 4m), (partial, 5m, 0m), (noLines, 0m, 0m));
        (await StatusesAsync(tx, unshipped, partial, noLines)).Should().Equal("SO", "RE", "SO");
        (await UpdatedByAsync(tx, partial)).Should().Be("lee");
    }

    [DatabaseFact, Trait("Id", "SD-UT-014"), Trait("Rule", "SD-BR-014")]
    public async Task Delete_RemovesTheClosing_AndEveryCallIsTheCompanys()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var customer = await CustomerAsync(tx);
        var order = await OrderAsync(tx, customer, "SO", From);
        var id = await Repository.InsertAsync(From, To, "kim", CompanyId, tx, None);
        var other = CompanyId + 1_000_000;

        (await Repository.CloseOrdersAsync(From, To, "kim", other, tx, None)).Should().Be(0);
        (await Repository.ListAsync(other, tx, None)).Should().BeEmpty();
        (await Repository.DeleteAsync(id, other, tx, None)).Should().BeFalse();
        await Repository.LockAsync(CompanyId, tx, None);
        (await Repository.DeleteAsync(id, CompanyId, tx, None)).Should().BeTrue();

        (await Repository.ListAsync(CompanyId, tx, None)).Should().NotContain(c => c.Id == id);
        (await StatusesAsync(tx, order)).Should().Equal("SO");
    }

    private static async Task<List<string>> StatusesAsync(IDbTransaction tx, params long[] ids)
    {
        var rows = (await tx.Connection!.QueryAsync<(long Id, string Status)>(
            "SELECT id, status FROM sd_sales_order WHERE id = ANY(@ids)", new { ids }, tx)).ToDictionary(r => r.Id, r => r.Status);
        return [.. ids.Select(i => rows[i])];
    }

    private static Task<string> UpdatedByAsync(IDbTransaction tx, long id) =>
        tx.Connection!.QuerySingleAsync<string>("SELECT updated_by FROM sd_sales_order WHERE id = @id", new { id }, tx);

    private static Task<long> CustomerAsync(IDbTransaction tx) =>
        tx.Connection!.QuerySingleAsync<long>(
            "INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@name, 't', 't') RETURNING id",
            new { name = "SOC" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant() }, tx);

    // An order in USD at rate 1 with (so qty, ship qty) lines on one item
    private static async Task<long> OrderAsync(IDbTransaction tx, long customer, string status, DateOnly soDt, params (decimal Qty, decimal Ship)[] lines)
    {
        var id = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_order (so_no, status, customer_id, so_dt, due_dt, currency_code, exchange_rate, business_place_id, created_by, updated_by)
            SELECT @soNo, @status, @customer, @soDt, @soDt, 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { soNo = "SO" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), status, customer, soDt }, tx);
        if (lines.Length == 0)
        {
            return id;
        }
        var item = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_item (item_cd, item_name, type, valid_flag, created_by, updated_by)
            VALUES (@cd, 'Closing item', 'INVENTORY', 'Y', 't', 't') RETURNING id
            """,
            new { cd = "SOC" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant() }, tx);
        for (var i = 0; i < lines.Length; i++)
        {
            await tx.Connection!.ExecuteAsync(
                """
                INSERT INTO sd_sales_order_line (sales_order_id, seq, item_id, so_qty, so_prc, so_amt, supply_amt, ship_qty, tax_code_id, created_by, updated_by)
                SELECT @id, @seq, @item, @qty, 1, @qty, @qty, @ship, id, 't', 't' FROM bc_tax_code WHERE tax_code = 'NONE'
                """,
                new { id, seq = i + 1, item, qty = lines[i].Qty, ship = lines[i].Ship }, tx);
        }
        return id;
    }
}
