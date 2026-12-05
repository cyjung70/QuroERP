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
/// Open sales order reads on real PostgreSQL (SD-UC-006, SD-UC-007, TASK-SD-011). Each test writes its own customers, under a new
/// name prefix, with orders and shipments in one transaction that is rolled back, then reads them with the repository and the rules
/// the service uses. The base currency is USD.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class OpenSalesOrderRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2)]);

    private IOpenSalesOrderRepository Repository => db.Get<IOpenSalesOrderRepository>();

    // Customer A: an open order (10 × 100 at −10%, 2 × 50) shipped 4 directly, 3 on a void shipment and its second line in full
    // through a bill-first invoice; a closed order and an order before the period. Customer B: an unshipped order 1 × 30.
    [DatabaseFact, Trait("Id", "SD-UT-960"), Trait("Id", "SD-UT-981"), Trait("Rule", "SD-BR-960")]
    public async Task Summary_CountsOpenOrdersOfThePeriod_AndShipmentsDirectOrBillFirst_NotVoidOrClosed()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var rows = await SummaryAsync(tx, new(Today.AddDays(-7), Today, data.Prefix.ToUpperInvariant(), null));

        // A: 900 + 100 = 1,000 ordered; 4 × 90 = 360 shipped directly and 2 × 50 = 100 through the bill-first invoice
        rows.Select(r => (r.CustomerId, r.SoAmt, r.ShippedAmt, r.RemainAmt))
            .Should().Equal((data.A, 1000m, 460m, 540m), (data.B, 30m, 0m, 30m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-961"), Trait("Id", "SD-UT-981"), Trait("Rule", "SD-BR-961")]
    public async Task Detail_ShowsTheLinesWithQtyToShip_OfOneCustomerOrEveryCustomer()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);
        var newer = await OrderAsync(tx, data, data.A, "RE", Today.AddDays(-1), (3m, 20m, 0m));

        var one = await DetailAsync(tx, new(Today.AddDays(-7), Today, data.Prefix, data.A));
        var every = await DetailAsync(tx, new(Today.AddDays(-7), Today, data.Prefix, null));

        // The fully shipped second line of the first order is left out; the newer order comes first
        one.Select(r => (r.SoNo, r.SoQty, r.ShippedQty, r.RemainQty, r.SoPrc, r.RemainAmt))
            .Should().Equal((newer.SoNo, 3m, 0m, 3m, 20m, 60m), (data.OrderA, 10m, 4m, 6m, 100m, 540m));
        every.Select(r => r.CustomerId).Should().Equal(data.A, data.A, data.B);
        one[0].ItemCd.Should().Be(data.Prefix + "I");
    }

    [DatabaseFact, Trait("Id", "SD-UT-960"), Trait("Rule", "SD-BR-960")]
    public async Task TheNamePrefix_ThePeriod_AndTheCompany_LimitTheOrders()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var onlyA = await SummaryAsync(tx, new(Today.AddDays(-7), Today, data.Prefix + "A", null));
        var older = await SummaryAsync(tx, new(Today.AddDays(-30), Today.AddDays(-20), data.Prefix, null));
        var otherCompany = await Repository.FindLinesAsync(new(Today.AddDays(-30), Today, data.Prefix, null), db.Company.CompanyId + 1_000_000, tx, None);

        onlyA.Select(r => r.CustomerId).Should().Equal(data.A);
        older.Should().ContainSingle().Which.SoAmt.Should().Be(5m);
        otherCompany.Should().BeEmpty();
        (await Repository.FindCustomerNameAsync(data.A, db.Company.CompanyId, tx, None)).Should().Be(data.Prefix + "A");
        (await Repository.FindCustomerNameAsync(data.A, db.Company.CompanyId + 1_000_000, tx, None)).Should().BeNull();
    }

    private async Task<IReadOnlyList<OpenOrderCustomer>> SummaryAsync(IDbTransaction tx, OpenOrderFilter filter) =>
        OpenSalesOrderReport.Summarize(
            await Repository.FindLinesAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindShipmentsAsync(filter, db.Company.CompanyId, tx, None), "USD", Rounder);

    private async Task<IReadOnlyList<OpenOrderDetail>> DetailAsync(IDbTransaction tx, OpenOrderFilter filter) =>
        OpenSalesOrderReport.Detail(
            await Repository.FindLinesAsync(filter, db.Company.CompanyId, tx, None),
            await Repository.FindShipmentsAsync(filter, db.Company.CompanyId, tx, None), "USD", Rounder);

    private sealed record Seeded(string Prefix, long A, long B, long Item, long Warehouse, long NoTax, string OrderA);

    private sealed record Order(long Id, string SoNo, IReadOnlyList<long> Lines);

    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var prefix = "OSO" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long A, long B, long C, long Item, long Warehouse, long NoTax)>(
            """
            WITH a AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'A', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@prefix || 'B', 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES ('X' || @prefix, 't', 't') RETURNING id),
                 i AS (INSERT INTO bc_item (item_cd, item_name, type, valid_flag, created_by, updated_by)
                       VALUES (@prefix || 'I', 'Open order item', 'INVENTORY', 'Y', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b), (SELECT id FROM c), (SELECT id FROM i),
                   (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE')
            """,
            new { prefix }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Warehouse", "@Item"), new { ids.Warehouse, ids.Item }, tx);
        var data = new Seeded(prefix, ids.A, ids.B, ids.Item, ids.Warehouse, ids.NoTax, "");

        var open = await OrderAsync(tx, data, ids.A, "RE", Today.AddDays(-2), (10m, 100m, -10m), (2m, 50m, 0m));
        await ShipAsync(tx, data, ids.A, "OP", (open.Lines[0], 4m, 100m, -10m));
        await ShipAsync(tx, data, ids.A, "VO", (open.Lines[0], 3m, 100m, -10m));
        await BillFirstAsync(tx, data, ids.A, open.Lines[1], 2m, 50m);
        await OrderAsync(tx, data, ids.A, "CL", Today.AddDays(-1), (1m, 999m, 0m));
        await OrderAsync(tx, data, ids.A, "SO", Today.AddDays(-25), (1m, 5m, 0m));
        await OrderAsync(tx, data, ids.B, "SO", Today, (1m, 30m, 0m));
        await OrderAsync(tx, data, ids.C, "SO", Today, (1m, 70m, 0m));
        return data with { OrderA = open.SoNo };
    }

    // An order in USD at rate 1; each line's amount and supply amount are qty × price × (1 + discount rate / 100)
    private static async Task<Order> OrderAsync(
        IDbTransaction tx, Seeded data, long customer, string status, DateOnly soDt, params (decimal Qty, decimal Prc, decimal DcRate)[] lines)
    {
        var soNo = "SO" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var id = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_order (so_no, status, customer_id, so_dt, due_dt, currency_code, exchange_rate, business_place_id, created_by, updated_by)
            SELECT @soNo, @status, @customer, @soDt, @soDt, 'USD', 1, id, 't', 't' FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { soNo, status, customer, soDt }, tx);
        var lineIds = new List<long>();
        for (var i = 0; i < lines.Length; i++)
        {
            var (qty, prc, dcRate) = lines[i];
            var amount = Math.Round(qty * prc * (1 + dcRate / 100), 2, MidpointRounding.AwayFromZero);
            lineIds.Add(await tx.Connection!.QuerySingleAsync<long>(
                """
                INSERT INTO sd_sales_order_line (sales_order_id, seq, item_id, so_qty, so_prc, dc_rate, so_amt, supply_amt, tax_code_id, created_by, updated_by)
                VALUES (@id, @seq, @item, @qty, @prc, @dcRate, @amount, @amount, @noTax, 't', 't') RETURNING id
                """,
                new { id, seq = i + 1, item = data.Item, qty, prc, dcRate, amount, noTax = data.NoTax }, tx));
        }
        return new Order(id, soNo, lineIds);
    }

    private static async Task ShipAsync(
        IDbTransaction tx, Seeded data, long customer, string status, params (long Line, decimal Qty, decimal Prc, decimal DcRate)[] lines)
    {
        var id = await ShipmentAsync(tx, data, customer, status);
        for (var i = 0; i < lines.Length; i++)
        {
            await ShipmentLineAsync(tx, data, id, i + 1, lines[i].Qty, lines[i].Prc, lines[i].DcRate, orderLine: lines[i].Line, invoiceLine: null);
        }
    }

    // A bill-first invoice line of the order line, and the shipment line that ships it (SD-BR-175, SD-BR-176)
    private static async Task BillFirstAsync(IDbTransaction tx, Seeded data, long customer, long orderLine, decimal qty, decimal prc)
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
                customer,
                today = Today,
                amount = qty * prc,
                warehouse = data.Warehouse,
                item = data.Item,
                qty,
                prc,
                noTax = data.NoTax,
                orderLine,
            },
            tx);
        var shipment = await ShipmentAsync(tx, data, customer, "BL");
        await ShipmentLineAsync(tx, data, shipment, 1, qty, prc, 0m, orderLine: null, invoiceLine);
    }

    private static Task<long> ShipmentAsync(IDbTransaction tx, Seeded data, long customer, string status) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_shipment (ship_no, customer_id, ship_dt, warehouse_id, business_place_id, currency_code, exchange_rate, status,
                                     billing_flow, created_by, updated_by)
            SELECT @no, @customer, @today, @warehouse, id, 'USD', 1, @status, 'SHIP_THEN_BILL', 't', 't' FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new { no = "SH" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), customer, today = Today, warehouse = data.Warehouse, status },
            tx);

    private static Task<int> ShipmentLineAsync(
        IDbTransaction tx, Seeded data, long shipment, int seq, decimal qty, decimal prc, decimal dcRate, long? orderLine, long? invoiceLine) =>
        tx.Connection!.ExecuteAsync(
            $"""
            INSERT INTO sd_shipment_line (shipment_id, seq, item_id, warehouse_id, location_id, lot_id, ship_qty, ship_prc, dc_rate,
                                          tax_code_id, sales_order_line_id, sales_invoice_line_id, created_by, updated_by)
            VALUES (@shipment, @seq, @item, @warehouse, {StarKeys.Location("@warehouse")}, {StarKeys.Lot("@item")}, @qty, @prc, @dcRate,
                    @noTax, @orderLine, @invoiceLine, 't', 't')
            """,
            new { shipment, seq, item = data.Item, warehouse = data.Warehouse, qty, prc, dcRate, noTax = data.NoTax, orderLine, invoiceLine },
            tx);
}
