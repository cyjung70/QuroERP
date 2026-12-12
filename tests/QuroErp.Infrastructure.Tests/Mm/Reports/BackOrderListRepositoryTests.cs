using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.GoodsReceipts;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm.Reports;

/// <summary>
/// Back order list reads on real PostgreSQL (MM-UC-007, TASK-MM-013). Each test writes its own items, customers, a goods receipt and
/// orders in one transaction that is rolled back, then reads them with the repository and the rules the service uses.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class BackOrderListRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private IBackOrderListRepository Repository => db.Get<IBackOrderListRepository>();

    // Receipt: 10 + 4 of the Inventory item and 1 of a service. Customer A: an open order of 8 (2 shipped) and a closed order of 5;
    // customer B: an unshipped order of 3 and a fully shipped order of 2; an open order of the service item.
    [DatabaseFact, Trait("Id", "MM-UT-151"), Trait("Id", "MM-UC-007-T03"), Trait("Rule", "MM-BR-151")]
    public async Task TheReceipt_ShowsTheOpenOrdersWithQtyLeft_OfItsInventoryItems()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = await ListAsync(tx, data.GrNo, db.Company.CompanyId);

        rows.Select(r => (r.ItemId, r.GrQty, r.CustomerId, r.SoNo, r.BoQty)).Should().Equal(
            (data.Item, 14m, data.A, data.OrderA, 6m),
            (data.Item, 14m, data.B, data.OrderB, 3m));
        rows[0].ItemCd.Should().Be(data.Prefix + "I");
        rows[0].SoDt.Should().Be(Today);
        rows[0].SalesOrderPath.Should().Be("/sd/sales-order/" + data.OrderA);
    }

    [DatabaseFact, Trait("Id", "MM-UC-007-T03"), Trait("Rule", "MM-BR-151")]
    public async Task AnotherReceiptNumber_OrAnotherCompany_ReadsNothing()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        (await ListAsync(tx, data.GrNo + "X", db.Company.CompanyId)).Should().BeEmpty();
        (await Repository.FindReceiptLinesAsync(data.GrNo, db.Company.CompanyId + 1_000_000, tx, None)).Should().BeEmpty();
        (await Repository.FindOrderLinesAsync([data.Item], db.Company.CompanyId + 1_000_000, tx, None)).Should().BeEmpty();
    }

    private async Task<IReadOnlyList<BackOrderRow>> ListAsync(IDbTransaction tx, string grNo, long companyId)
    {
        var receipt = await Repository.FindReceiptLinesAsync(grNo, companyId, tx, None);
        long[] items = [.. receipt.Select(l => l.ItemId).Distinct()];
        var orders = items.Length == 0 ? [] : await Repository.FindOrderLinesAsync(items, companyId, tx, None);
        return BackOrderList.Build(receipt, orders);
    }

    private sealed record Seeded(string Prefix, string GrNo, long A, long B, long Item, long Service, long NoTax, string OrderA, string OrderB);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "BO" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long A, long B, long Item, long Service, long Warehouse, long NoTax)>(
            """
            WITH a AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'A', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'B', 't', 't') RETURNING id),
                 i AS (INSERT INTO bc_item (item_cd, item_name, type, valid_flag, created_by, updated_by)
                       VALUES (@prefix || 'I', 'Back order item', 'INVENTORY', 'Y', 't', 't') RETURNING id),
                 s AS (INSERT INTO bc_item (item_cd, item_name, type, valid_flag, created_by, updated_by)
                       VALUES (@prefix || 'S', 'Back order service', 'SERVICE', 'Y', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b), (SELECT id FROM i), (SELECT id FROM s),
                   (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE')
            """,
            new { prefix }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Warehouse", "@Item, @Service"), new { ids.Warehouse, ids.Item, ids.Service }, tx);

        var grNo = prefix + "GR";
        await tx.Connection!.ExecuteAsync(
            $"""
            WITH r AS (INSERT INTO mm_goods_receipt (gr_no, gr_dt, warehouse_id, currency_code, exchange_rate, business_place_id,
                                                     created_by, updated_by)
                       SELECT @grNo, @today, @warehouse, 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default RETURNING id)
            INSERT INTO mm_goods_receipt_line (goods_receipt_id, seq, item_id, gr_qty, gr_prc, gr_amt, warehouse_id, location_id, lot_id,
                                               tax_code_id, created_by, updated_by)
            SELECT r.id, x.seq, x.item, x.qty, 1, x.qty, @warehouse, {StarKeys.Location("@warehouse")},
                   (SELECT id FROM mm_lot WHERE item_id = x.item AND lot_no = '*'), @noTax, 't', 't'
            FROM r, (VALUES (1, @item, 10.0), (2, @service, 1.0), (3, @item, 4.0)) AS x(seq, item, qty)
            """,
            new { grNo, today = Today, warehouse = ids.Warehouse, item = ids.Item, service = ids.Service, noTax = ids.NoTax }, tx);

        var orderA = await OrderAsync(tx, ids.A, "RE", ids.Item, 8m, 2m, ids.NoTax);
        await OrderAsync(tx, ids.A, "CL", ids.Item, 5m, 0m, ids.NoTax);
        var orderB = await OrderAsync(tx, ids.B, "SO", ids.Item, 3m, 0m, ids.NoTax);
        await OrderAsync(tx, ids.B, "RE", ids.Item, 2m, 2m, ids.NoTax);
        await OrderAsync(tx, ids.B, "SO", ids.Service, 1m, 0m, ids.NoTax);
        return new Seeded(prefix, grNo, ids.A, ids.B, ids.Item, ids.Service, ids.NoTax, orderA, orderB);
    }

    private static async Task<string> OrderAsync(
        IDbTransaction tx, long customer, string status, long item, decimal qty, decimal shipQty, long noTax)
    {
        var soNo = "SO" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        await tx.Connection!.ExecuteAsync(
            """
            WITH o AS (INSERT INTO sd_sales_order (so_no, status, customer_id, so_dt, currency_code, exchange_rate, business_place_id,
                                                   created_by, updated_by)
                       SELECT @soNo, @status, @customer, @today, 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
                       RETURNING id)
            INSERT INTO sd_sales_order_line (sales_order_id, seq, item_id, so_qty, so_prc, so_amt, supply_amt, ship_qty, tax_code_id,
                                             created_by, updated_by)
            SELECT o.id, 1, @item, @qty, 1, @qty, @qty, @shipQty, @noTax, 't', 't' FROM o
            """,
            new { soNo, status, customer, today = Today, item, qty, shipQty, noTax }, tx);
        return soNo;
    }
}
