using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm.Reports;

/// <summary>
/// Item transaction reads on real PostgreSQL (MM-UC-025, TASK-MM-037). Each test writes documents of its own item in one transaction
/// that is rolled back, then reads the lines with the repository and builds the rows with the rules the service uses.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class ItemTransactionRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 11, 20);
    private static readonly ItemTransactionPeriod Period = new(Day.AddDays(-10), Day);

    private IItemTransactionRepository Repository => db.Get<IItemTransactionRepository>();

    [DatabaseFact, Trait("Id", "MM-UC-025-T01"), Trait("Id", "MM-UC-025-T05"), Trait("Id", "MM-UC-025-T06"), Trait("Rule", "MM-BR-819")]
    public async Task EveryNineTypes_ShowWithTheSumOfTheItemsLines_AndATransferOnBothWarehouses()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx, "INVENTORY");
        var day = Day.AddDays(-1);
        await DocumentAsync(tx, m, "PO", day, [2m, 3m], amount: 10m);
        await DocumentAsync(tx, m, "GR", day, [4m], amount: 8m);
        await DocumentAsync(tx, m, "UR", day, [1m], amount: 2m);
        await DocumentAsync(tx, m, "TR", day, [5m], amount: 0m);
        await DocumentAsync(tx, m, "SO", day, [6m], amount: 12m);
        await DocumentAsync(tx, m, "SH", day, [6m], amount: 2m);
        await DocumentAsync(tx, m, "IV", day, [6m], amount: 12m);
        await DocumentAsync(tx, m, "CM", day, [-1m], amount: -2m);
        await DocumentAsync(tx, m, "CT", day, [-2m], amount: -4m);

        var rows = await RowsAsync(tx, m.Item);

        rows.Select(r => (r.Type, r.WarehouseCode, r.Qty, r.Amount)).Should().Equal(
            ("PO", m.MainCode, 5m, 20m), ("GR", m.MainCode, 4m, 8m), ("UR", m.MainCode, 1m, 2m), ("TR", m.MainCode, -5m, 0m),
            ("TR", m.ConsignCode, 5m, 0m), ("SO", null, 6m, 12m), ("SH", m.MainCode, -6m, 12m), ("IV", m.MainCode, -6m, 12m),
            ("CM", m.MainCode, 1m, 2m), ("CT", m.MainCode, -2m, 4m));
        rows.Where(r => r.Type is "PO" or "GR").Should().OnlyContain(r => r.PartnerName == "Vendor " + m.Key);
        rows.Where(r => r.Type is "SO" or "SH" or "IV" or "CM").Should().OnlyContain(r => r.PartnerName == "Customer " + m.Key);
    }

    [DatabaseFact, Trait("Id", "MM-UC-025-T03"), Trait("Rule", "MM-BR-819")]
    public async Task VoidDocuments_AreLeftOut()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx, "INVENTORY");
        await DocumentAsync(tx, m, "PO", Day, [1m], amount: 1m, status: "CN");
        await DocumentAsync(tx, m, "PO", Day, [1m], amount: 1m, status: "DR");
        await DocumentAsync(tx, m, "GR", Day, [1m], amount: 0m);
        await DocumentAsync(tx, m, "SH", Day, [1m], amount: 1m, status: "VO");
        await DocumentAsync(tx, m, "IV", Day, [1m], amount: 1m, status: "VO");
        await DocumentAsync(tx, m, "CM", Day, [-1m], amount: -1m, status: "VO");
        await DocumentAsync(tx, m, "IV", Day, [2m], amount: 3m);

        var rows = await RowsAsync(tx, m.Item);

        rows.Select(r => (r.Type, r.Qty)).Should().Equal(("IV", -2m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-025-T04"), Trait("Id", "MM-UC-025-T02"), Trait("Rule", "MM-BR-819")]
    public async Task ANonInventoryItem_ShowsItsOrdersShipmentsAndInvoices()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx, "SERVICE");
        await DocumentAsync(tx, m, "PO", Day, [1m], amount: 5m);
        await DocumentAsync(tx, m, "SO", Day, [2m], amount: 8m);
        await DocumentAsync(tx, m, "SH", Day, [2m], amount: 4m);
        await DocumentAsync(tx, m, "IV", Day, [2m], amount: 8m);

        var rows = await RowsAsync(tx, m.Item);

        rows.Select(r => (r.Type, r.Qty, r.Amount)).Should().Equal(("PO", 1m, 5m), ("SO", 2m, 8m), ("SH", -2m, 8m), ("IV", -2m, 8m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-025-T08"), Trait("Id", "MM-UC-025-T07"), Trait("Rule", "MM-BR-819")]
    public async Task ThePeriod_IncludesBothDays_AndTheRowsAreNewestFirst()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx, "INVENTORY");
        await DocumentAsync(tx, m, "SO", Period.From.AddDays(-1), [1m], amount: 1m);
        await DocumentAsync(tx, m, "SO", Period.From, [2m], amount: 1m);
        await DocumentAsync(tx, m, "SO", Period.From.AddDays(3), [3m], amount: 1m);
        await DocumentAsync(tx, m, "SO", Period.To, [4m], amount: 1m);
        await DocumentAsync(tx, m, "SO", Period.To.AddDays(1), [5m], amount: 1m);

        var rows = await RowsAsync(tx, m.Item);

        rows.Select(r => (r.DocDt, r.Qty)).Should().Equal((Period.To, 4m), (Period.From.AddDays(3), 3m), (Period.From, 2m));
    }

    [DatabaseFact, Trait("Id", "MM-UT-819")]
    public async Task AnotherCompany_ReadsNeitherTheItemNorItsLines()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx, "INVENTORY");
        await DocumentAsync(tx, m, "SO", Day, [1m], amount: 1m);
        var other = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('IT-KR', 'Transactions KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);

        (await Repository.FindItemAsync(m.Item, db.Company.CompanyId, tx, None))!.ItemCd.Should().Be(m.Key);
        (await Repository.FindItemAsync(m.Item, other, tx, None)).Should().BeNull();
        (await Repository.FindLinesAsync(m.Item, Period, other, tx, None)).Should().BeEmpty();
    }

    private sealed record Masters(
        string Key, long Item, long Main, string MainCode, long Consign, string ConsignCode, long Vendor, long Customer, long NoTax,
        long Place);

    // A new item of the type, the default and consignment warehouses, a vendor, a customer, the tax code NONE and the default
    // business place
    private static async Task<Masters> MastersAsync(IDbTransaction tx, string itemType)
    {
        var key = "IT" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long Item, long Main, string MainCode, long Consign, string ConsignCode, long Vendor,
            long Customer, long NoTax, long Place)>(
            """
            WITH i AS (INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, created_by, updated_by)
                       VALUES (@key, 'Transaction item', @itemType, 'HW', 'Y', 't', 't') RETURNING id),
                 v AS (INSERT INTO bc_vendor (v_name, created_by, updated_by) VALUES ('Vendor ' || @key, 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES ('Customer ' || @key, 't', 't') RETURNING id)
            SELECT (SELECT id FROM i), m.id, m.warehouse_code, s.id, s.warehouse_code, (SELECT id FROM v), (SELECT id FROM c),
                   (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE'), (SELECT id FROM bc_business_place WHERE is_default)
            FROM bc_warehouse m, bc_warehouse s
            WHERE m.is_default AND s.warehouse_code = 'CONSIGN'
            """,
            new { key, itemType }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Main, @Consign", "@Item"), new { ids.Main, ids.Consign, ids.Item }, tx);
        return new Masters(key, ids.Item, ids.Main, ids.MainCode, ids.Consign, ids.ConsignCode, ids.Vendor, ids.Customer, ids.NoTax, ids.Place);
    }

    // A document of the type with a line per quantity, each line with the amount; the header has the status when given
    private static async Task DocumentAsync(
        IDbTransaction tx, Masters m, string type, DateOnly day, decimal[] qtys, decimal amount, string? status = null)
    {
        var no = type + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var location = StarKeys.Location("@Main");
        var lot = StarKeys.Lot("@Item");
        var header = type switch
        {
            "PO" => """
                INSERT INTO mm_purchase_order (po_no, status, vendor_id, po_dt, warehouse_id, currency_code, exchange_rate, business_place_id,
                                               created_by, updated_by)
                VALUES (@No, coalesce(@Status, 'PO'), @Vendor, @Day, @Main, 'USD', 1, @Place, 't', 't') RETURNING id
                """,
            "GR" => """
                INSERT INTO mm_goods_receipt (gr_no, vendor_id, gr_dt, tot_gr_amt, warehouse_id, currency_code, exchange_rate,
                                              business_place_id, created_by, updated_by)
                VALUES (@No, @Vendor, @Day, @Total, @Main, 'USD', 1, @Place, 't', 't') RETURNING id
                """,
            "UR" => """
                INSERT INTO mm_unplanned_receipt (ur_no, ur_dt, warehouse_id, created_by, updated_by)
                VALUES (@No, @Day, @Main, 't', 't') RETURNING id
                """,
            "TR" => """
                INSERT INTO mm_stock_transfer (transfer_no, transfer_dt, from_warehouse_id, to_warehouse_id, created_by, updated_by)
                VALUES (@No, @Day, @Main, @Consign, 't', 't') RETURNING id
                """,
            "SO" => """
                INSERT INTO sd_sales_order (so_no, status, customer_id, so_dt, currency_code, exchange_rate, business_place_id,
                                            created_by, updated_by)
                VALUES (@No, 'SO', @Customer, @Day, 'USD', 1, @Place, 't', 't') RETURNING id
                """,
            "SH" => """
                INSERT INTO sd_shipment (ship_no, customer_id, ship_dt, warehouse_id, currency_code, exchange_rate, status, business_place_id,
                                         created_by, updated_by)
                VALUES (@No, @Customer, @Day, @Main, 'USD', 1, coalesce(@Status, 'OP'), @Place, 't', 't') RETURNING id
                """,
            "IV" or "CM" => """
                INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                              warehouse_id, business_place_id, created_by, updated_by)
                VALUES (@No, @Customer, @Day, @Total, @Total, @Type, coalesce(@Status, 'OP'), 'USD', 1, @Main, @Place, 't', 't') RETURNING id
                """,
            "CT" => """
                INSERT INTO mm_stock_count (ct_no, ct_dt, warehouse_id, created_by, updated_by)
                VALUES (@No, @Day, @Main, 't', 't') RETURNING id
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };
        var line = type switch
        {
            "PO" => """
                INSERT INTO mm_purchase_order_line (purchase_order_id, seq, item_id, po_qty, po_prc, po_amt, tax_code_id, created_by, updated_by)
                VALUES (@Id, @Seq, @Item, @Qty, 1, @Amount, @NoTax, 't', 't')
                """,
            "GR" => $"""
                INSERT INTO mm_goods_receipt_line (goods_receipt_id, seq, item_id, gr_qty, gr_prc, gr_amt, warehouse_id, tax_code_id,
                                                   location_id, lot_id, created_by, updated_by)
                VALUES (@Id, @Seq, @Item, @Qty, 1, @Amount, @Main, @NoTax, {location}, {lot}, 't', 't')
                """,
            "UR" => $"""
                INSERT INTO mm_unplanned_receipt_line (unplanned_receipt_id, seq, item_id, ur_qty, ur_amt, warehouse_id, location_id, lot_id,
                                                       created_by, updated_by)
                VALUES (@Id, @Seq, @Item, @Qty, @Amount, @Main, {location}, {lot}, 't', 't')
                """,
            "TR" => $"""
                INSERT INTO mm_stock_transfer_line (stock_transfer_id, seq, item_id, qty, prc, amt, lot_id, from_location_id, to_location_id,
                                                    created_by, updated_by)
                VALUES (@Id, @Seq, @Item, @Qty, 0, @Amount, {lot}, {location}, {StarKeys.Location("@Consign")}, 't', 't')
                """,
            "SO" => """
                INSERT INTO sd_sales_order_line (sales_order_id, seq, item_id, so_qty, so_prc, so_amt, tax_code_id, created_by, updated_by)
                VALUES (@Id, @Seq, @Item, @Qty, 1, @Amount, @NoTax, 't', 't')
                """,
            // The shipment line amount is qty × price
            "SH" => $"""
                INSERT INTO sd_shipment_line (shipment_id, seq, item_id, warehouse_id, ship_qty, ship_prc, tax_code_id, lot_id, location_id,
                                              created_by, updated_by)
                VALUES (@Id, @Seq, @Item, @Main, @Qty, @Amount, @NoTax, {lot}, {location}, 't', 't')
                """,
            "IV" or "CM" => $"""
                INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, dn_qty, dn_prc, dn_amt, supply_amt, warehouse_id,
                                                   location_id, lot_id, tax_code_id, created_by, updated_by)
                VALUES (@Id, @Seq, @Item, @Qty, 1, @Amount, @Amount, @Main, {location}, {lot}, @NoTax, 't', 't')
                """,
            _ => $"""
                INSERT INTO mm_stock_count_line (stock_count_id, seq, item_id, new_qty, dif_qty, dif_amt, location_id, lot_id, created_by,
                                                 updated_by)
                VALUES (@Id, @Seq, @Item, @Qty, @Qty, @Amount, {location}, {lot}, 't', 't')
                """,
        };
        var id = await tx.Connection!.QuerySingleAsync<long>(header, new
        {
            No = no,
            Status = status,
            Type = type,
            m.Vendor,
            m.Customer,
            m.Main,
            m.Consign,
            m.Place,
            Day = day,
            Total = amount * qtys.Length,
        }, tx);
        for (var i = 0; i < qtys.Length; i++)
        {
            await tx.Connection!.ExecuteAsync(line, new { Id = id, Seq = i + 1, m.Item, m.Main, m.Consign, m.NoTax, Qty = qtys[i], Amount = amount }, tx);
        }
    }

    private async Task<IReadOnlyList<ItemTransaction>> RowsAsync(IDbTransaction tx, long item) =>
        ItemTransactionRules.Build(await Repository.FindLinesAsync(item, Period, db.Company.CompanyId, tx, None));
}
