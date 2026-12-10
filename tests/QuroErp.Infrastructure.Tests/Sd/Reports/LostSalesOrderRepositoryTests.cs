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
/// Lost sales order reads on real PostgreSQL (SD-UC-008, SD-UC-009, TASK-SD-013). Each test writes its own items, under a new code
/// prefix and item class, with orders and shipments in one transaction that is rolled back, then reads them with the repository
/// and the rules the service uses. The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class LostSalesOrderRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2)]);

    private ILostSalesOrderRepository Repository => db.Get<ILostSalesOrderRepository>();

    // Item A (class <prefix>H, in use, 25 on hand): a closed order of 10 × 100 at −10% that shipped 4 directly, 3 on a void
    // shipment and 1 through a bill-first invoice; an open order and a closed order before the period. Item B (class <prefix>E,
    // not in use): a closed order of 2 × 30, not shipped.
    [DatabaseFact, Trait("Id", "SD-UT-962"), Trait("Id", "SD-UT-981"), Trait("Rule", "SD-BR-962")]
    public async Task Summary_CountsClosedOrdersOfThePeriod_AndShipmentsDirectOrBillFirst_NotVoid()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = await SummaryAsync(tx, Filter(data.Prefix));

        // A: 900 ordered; 4 × 90 = 360 shipped directly and 1 × 90 through the bill-first invoice; 5 × 90 = 450 lost
        rows.Select(r => (r.ItemClass, r.SoQty, r.SoAmt, r.SalesQty, r.SalesAmt, r.LostQty, r.LostAmt))
            .Should().Equal((data.Prefix + "E", 2m, 60m, 0m, 0m, 2m, 60m), (data.Prefix + "H", 10m, 900m, 5m, 450m, 5m, 450m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-963"), Trait("Id", "SD-UT-981"), Trait("Rule", "SD-BR-963")]
    public async Task Detail_ShowsTheLostLines_WithTheItemsCurrentStock()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = await DetailAsync(tx, Filter(data.Prefix));

        rows.Select(r => (r.ItemClass, r.ItemCd, r.SoNo, r.OnhandQty, r.SoQty, r.ShippedQty, r.LostQty, r.SoPrc, r.LostAmt))
            .Should().Equal(
                (data.Prefix + "E", data.Prefix + "B", data.OrderB, 0m, 2m, 0m, 2m, 30m, 60m),
                (data.Prefix + "H", data.Prefix + "A", data.OrderA, 25m, 10m, 5m, 5m, 100m, 450m));
        rows[1].CustomerName.Should().Be(data.Prefix + "C");
    }

    [DatabaseFact, Trait("Id", "SD-UT-962"), Trait("Rule", "SD-BR-962")]
    public async Task TheItemConditions_ThePeriod_AndTheCompany_LimitTheLines()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var inUse = await SummaryAsync(tx, Filter(data.Prefix) with { Valid = "Y" });
        var notInUse = await SummaryAsync(tx, Filter(data.Prefix) with { Valid = "N" });
        var classH = await SummaryAsync(tx, Filter(data.Prefix) with { ItemClass = data.Prefix + "H" });
        var service = await SummaryAsync(tx, Filter(data.Prefix) with { ItemType = "SERVICE" });
        var older = await SummaryAsync(tx, Filter(data.Prefix) with { From = Today.AddDays(-30), To = Today.AddDays(-20) });
        var otherCompany = await Repository.FindLinesAsync(Filter(data.Prefix), db.Company.CompanyId + 1_000_000, tx, None);

        inUse.Select(r => r.ItemClass).Should().Equal(data.Prefix + "H");
        notInUse.Select(r => r.ItemClass).Should().Equal(data.Prefix + "E");
        classH.Select(r => r.ItemClass).Should().Equal(data.Prefix + "H");
        service.Should().BeEmpty();
        older.Should().ContainSingle().Which.LostAmt.Should().Be(5m);
        otherCompany.Should().BeEmpty();
    }

    // The item code prefix is the start of the item code
    private static LostOrderFilter Filter(string prefix) => new(Today.AddDays(-7), Today, null, null, null, prefix);

    private async Task<IReadOnlyList<LostOrderClass>> SummaryAsync(IDbTransaction tx, LostOrderFilter filter) =>
        LostSalesOrderReport.Summarize(
            await Repository.FindLinesAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindShipmentsAsync(filter, db.Company.CompanyId, tx, None), "USD", Rounder);

    private async Task<IReadOnlyList<LostOrderDetail>> DetailAsync(IDbTransaction tx, LostOrderFilter filter) =>
        LostSalesOrderReport.Detail(
            await Repository.FindLinesAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindShipmentsAsync(filter, db.Company.CompanyId, tx, None), "USD", Rounder);

    private sealed record Seeded(string Prefix, long Customer, long A, long B, long Warehouse, long NoTax, string OrderA, string OrderB);

    private sealed record Order(long Id, string SoNo, IReadOnlyList<long> Lines);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "LSO" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long Customer, long A, long B, long Warehouse, long NoTax)>(
            """
            WITH c AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'C', 't', 't') RETURNING id),
                 a AS (INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, created_by, updated_by)
                       VALUES (@prefix || 'A', 'Lost order item A', 'INVENTORY', @prefix || 'H', 'Y', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, created_by, updated_by)
                       VALUES (@prefix || 'B', 'Lost order item B', 'INVENTORY', @prefix || 'E', 'N', 't', 't') RETURNING id)
            SELECT (SELECT id FROM c), (SELECT id FROM a), (SELECT id FROM b),
                   (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE')
            """,
            new { prefix }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Warehouse", "@A, @B"), new { ids.Warehouse, ids.A, ids.B }, tx);
        await tx.Connection!.ExecuteAsync(
            $"""
            INSERT INTO mm_onhand (item_id, warehouse_id, location_id, lot_id, onhand_qty, created_by, updated_by)
            VALUES (@A, @Warehouse, {StarKeys.Location("@Warehouse")}, {StarKeys.Lot("@A")}, 25, 't', 't')
            """,
            new { ids.A, ids.Warehouse }, tx);
        var data = new Seeded(prefix, ids.Customer, ids.A, ids.B, ids.Warehouse, ids.NoTax, "", "");

        var closedA = await OrderAsync(tx, data, "CL", Today.AddDays(-2), (ids.A, 10m, 100m, -10m));
        await ShipAsync(tx, data, "OP", closedA.Lines[0], 4m, 100m, -10m);
        await ShipAsync(tx, data, "VO", closedA.Lines[0], 3m, 100m, -10m);
        await BillFirstAsync(tx, data, closedA.Lines[0], 1m, 90m);
        var closedB = await OrderAsync(tx, data, "CL", Today.AddDays(-1), (ids.B, 2m, 30m, 0m));
        await OrderAsync(tx, data, "RE", Today.AddDays(-1), (ids.A, 1m, 999m, 0m));
        await OrderAsync(tx, data, "CL", Today.AddDays(-25), (ids.A, 1m, 5m, 0m));
        return data with { OrderA = closedA.SoNo, OrderB = closedB.SoNo };
    }

    // An order in USD at rate 1; each line's amount and supply amount are qty × price × (1 + discount rate / 100)
    private static async Task<Order> OrderAsync(
        IDbTransaction tx, Seeded data, string status, DateOnly soDt, params (long Item, decimal Qty, decimal Prc, decimal DcRate)[] lines)
    {
        var soNo = "SO" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var id = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_order (so_no, status, customer_id, so_dt, due_dt, currency_code, exchange_rate, business_place_id, created_by, updated_by)
            SELECT @soNo, @status, @customer, @soDt, @soDt, 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { soNo, status, customer = data.Customer, soDt }, tx);
        var lineIds = new List<long>();
        for (var i = 0; i < lines.Length; i++)
        {
            var (item, qty, prc, dcRate) = lines[i];
            var amount = Math.Round(qty * prc * (1 + dcRate / 100), 2, MidpointRounding.AwayFromZero);
            lineIds.Add(await tx.Connection!.QuerySingleAsync<long>(
                """
                INSERT INTO sd_sales_order_line (sales_order_id, seq, item_id, so_qty, so_prc, dc_rate, so_amt, supply_amt, tax_code_id, created_by, updated_by)
                VALUES (@id, @seq, @item, @qty, @prc, @dcRate, @amount, @amount, @noTax, 't', 't') RETURNING id
                """,
                new { id, seq = i + 1, item, qty, prc, dcRate, amount, noTax = data.NoTax }, tx));
        }
        return new Order(id, soNo, lineIds);
    }

    private static async Task ShipAsync(IDbTransaction tx, Seeded data, string status, long orderLine, decimal qty, decimal prc, decimal dcRate)
    {
        var id = await ShipmentAsync(tx, data, status);
        await ShipmentLineAsync(tx, data, id, qty, prc, dcRate, orderLine, invoiceLine: null);
    }

    // A bill-first invoice line of the order line, and the shipment line that ships it (SD-BR-175, SD-BR-176)
    private static async Task BillFirstAsync(IDbTransaction tx, Seeded data, long orderLine, decimal qty, decimal prc)
    {
        var invoiceLine = await tx.Connection!.QuerySingleAsync<long>(
            $"""
            WITH d AS (INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                                     warehouse_id, business_place_id, created_by, updated_by)
                       SELECT @no, @customer, @today, @amount, @amount, 'IV', 'OP', 'USD', 1, @warehouse, id, 't', 't'
                       FROM bc_business_place WHERE is_default RETURNING id)
            INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, dn_qty, dn_prc, dn_amt, supply_amt, warehouse_id, location_id,
                                               lot_id, tax_code_id, sales_order_line_id, created_by, updated_by)
            SELECT id, 1, @item, @qty, @prc, @amount, @amount, @warehouse, {StarKeys.Location("@warehouse")}, {StarKeys.Lot("@item")}, @noTax,
                   @orderLine, 't', 't' FROM d
            RETURNING id
            """,
            new
            {
                no = "DN" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                customer = data.Customer,
                today = Today,
                amount = qty * prc,
                warehouse = data.Warehouse,
                item = data.A,
                qty,
                prc,
                noTax = data.NoTax,
                orderLine,
            },
            tx);
        var shipment = await ShipmentAsync(tx, data, "BL");
        await ShipmentLineAsync(tx, data, shipment, qty, prc, 0m, orderLine: null, invoiceLine);
    }

    private static Task<long> ShipmentAsync(IDbTransaction tx, Seeded data, string status) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_shipment (ship_no, customer_id, ship_dt, warehouse_id, business_place_id, currency_code, exchange_rate, status,
                                     billing_flow, created_by, updated_by)
            SELECT @no, @customer, @today, @warehouse, id, 'USD', 1, @status, 'SHIP_THEN_BILL', 't', 't' FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new
            {
                no = "SH" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                customer = data.Customer,
                today = Today,
                warehouse = data.Warehouse,
                status,
            },
            tx);

    private static Task<int> ShipmentLineAsync(
        IDbTransaction tx, Seeded data, long shipment, decimal qty, decimal prc, decimal dcRate, long? orderLine, long? invoiceLine) =>
        tx.Connection!.ExecuteAsync(
            $"""
            INSERT INTO sd_shipment_line (shipment_id, seq, item_id, warehouse_id, location_id, lot_id, ship_qty, ship_prc, dc_rate,
                                          tax_code_id, sales_order_line_id, sales_invoice_line_id, created_by, updated_by)
            VALUES (@shipment, 1, @item, @warehouse, {StarKeys.Location("@warehouse")}, {StarKeys.Lot("@item")}, @qty, @prc, @dcRate,
                    @noTax, @orderLine, @invoiceLine, 't', 't')
            """,
            new { shipment, item = data.A, warehouse = data.Warehouse, qty, prc, dcRate, noTax = data.NoTax, orderLine, invoiceLine },
            tx);
}
