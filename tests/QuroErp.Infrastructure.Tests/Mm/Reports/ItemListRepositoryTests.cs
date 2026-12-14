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
/// Item stock list reads on real PostgreSQL (MM-UC-009, TASK-MM-017). Each test makes items of its own item class with on-hand rows
/// and invoices in one transaction that is rolled back, then reads the list with the repository.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class ItemListRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly (DateOnly From, DateOnly To) Month = ItemStockListRules.SalesMonthOf(Today);

    private IItemListRepository Repository => db.Get<IItemListRepository>();

    [DatabaseFact, Trait("Id", "MM-UC-009-T01"), Trait("Id", "MM-UT-652"), Trait("Rule", "MM-BR-652")]
    public async Task OnHandAndSalesQty_ArePerItemAndWarehouse_AndSalesQtyIsThisMonthsInvoicesWithoutVoid()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m, "A", location: "R-01", upcCode: m.Key + "9", salesPrice: 3m, fobPrice: 1.25m, reorderPoint: 6m);
        await OnHandAsync(tx, item, m.Main, 10m);
        await OnHandAsync(tx, item, m.Consign, 4m);
        await InvoiceAsync(tx, m, item, m.Main, "IV", "OP", Today, 5m);
        await InvoiceAsync(tx, m, item, m.Main, "CM", "OP", Today, -2m);
        await InvoiceAsync(tx, m, item, m.Main, "IV", "VO", Today, 7m);
        await InvoiceAsync(tx, m, item, m.Main, "IV", "OP", Month.From.AddDays(-1), 9m);
        await InvoiceAsync(tx, m, item, m.Consign, "IV", "OP", Today, 1m);

        var all = (await RowsAsync(tx, m, warehouseId: null)).Single();
        var main = (await RowsAsync(tx, m, warehouseId: m.Main)).Single();

        (all.OnhandQty, all.SalesQty).Should().Be((14m, 4m));
        (main.OnhandQty, main.SalesQty).Should().Be((10m, 3m));
        all.Should().Be(new ItemStockListRow(item, m.Key + "A", "List item", m.ItemClass, false, 14m, 6m, 3m, 1.25m, 4m, "R-01", m.Key + "9", false));
    }

    [DatabaseFact, Trait("Id", "MM-UC-009-T01"), Trait("Id", "MM-UT-651"), Trait("Rule", "MM-BR-651")]
    public async Task StockOption_FiltersByTheOnHandOfTheWarehouse()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var minus = await ItemAsync(tx, m, "M");
        var plus = await ItemAsync(tx, m, "P");
        await ItemAsync(tx, m, "Z");
        await OnHandAsync(tx, minus, m.Main, -3m);
        await OnHandAsync(tx, plus, m.Main, 5m);
        await OnHandAsync(tx, plus, m.Consign, -5m);

        string[] Codes(IEnumerable<ItemStockListRow> rows) => [.. rows.Select(r => r.ItemCd[m.Key.Length..])];

        Codes(await RowsAsync(tx, m, null, StockViewOption.Minus)).Should().Equal("M");
        Codes(await RowsAsync(tx, m, null, StockViewOption.Zero)).Should().Equal("P", "Z");
        Codes(await RowsAsync(tx, m, null, StockViewOption.MinusZero)).Should().Equal("M", "P", "Z");
        Codes(await RowsAsync(tx, m, m.Consign, StockViewOption.Minus)).Should().Equal("P");
        Codes(await RowsAsync(tx, m, null, StockViewOption.All)).Should().Equal("M", "P", "Z");
    }

    [DatabaseFact, Trait("Id", "MM-UC-009-T01"), Trait("Id", "MM-UT-651"), Trait("Rule", "MM-BR-651")]
    public async Task Conditions_TypeUseFlagCodePrefixAndRows_AndTheImageOfTheItemGroup()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        await ItemAsync(tx, m, "A2");
        await ItemAsync(tx, m, "A1", validFlag: "N");
        await ItemAsync(tx, m, "A3", type: "SERVICE");
        var grouped = await ItemAsync(tx, m, "B1");
        var owner = await ItemAsync(tx, m, "B2");
        await tx.Connection!.ExecuteAsync(
            """
            UPDATE bc_item SET item_group_cd = @group WHERE id IN (@grouped, @owner);
            UPDATE bc_item SET img = '\xFFD8'::bytea WHERE id = @owner;
            """,
            new { group = m.Key + "G", grouped, owner }, tx);

        var used = await RowsAsync(tx, m, null);
        var every = await RowsAsync(tx, m, null, valid: null);
        var prefix = await RowsAsync(tx, m, null, valid: null, itemCdPrefix: m.Key + "A");
        var two = await RowsAsync(tx, m, null, rows: 2);
        var services = await RowsAsync(tx, m, null, itemType: "SERVICE");

        used.Select(r => (r.ItemCd[m.Key.Length..], r.HasImage)).Should().Equal(("A2", false), ("B1", true), ("B2", true));
        every.Select(r => (r.ItemCd[m.Key.Length..], r.Unused)).Should().Equal(("A1", true), ("A2", false), ("B1", false), ("B2", false));
        prefix.Select(r => r.ItemCd[m.Key.Length..]).Should().Equal("A1", "A2");
        two.Select(r => r.ItemCd[m.Key.Length..]).Should().Equal("A2", "B1");
        services.Select(r => r.ItemCd[m.Key.Length..]).Should().Equal("A3");
    }

    [DatabaseFact, Trait("Id", "MM-UT-654"), Trait("Rule", "MM-BR-654")]
    public async Task Page_IsTheRowsOfTheListInsideTheMostRows_WithTheRowCount()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        foreach (var suffix in new[] { "D", "B", "E", "A", "C" })
        {
            await ItemAsync(tx, m, suffix);
        }

        // The most rows 4 of the 5 items
        var filter = Filter(m, null, StockViewOption.All, "Y", null, 4, "INVENTORY");
        var first = await Repository.FindPageAsync(filter, 0, 3, db.Company.CompanyId, tx, None);
        var last = await Repository.FindPageAsync(filter, 3, 1, db.Company.CompanyId, tx, None);
        var past = await Repository.FindPageAsync(filter, 4, 0, db.Company.CompanyId, tx, None);

        first.Rows.Select(r => r.ItemCd[m.Key.Length..]).Should().Equal("A", "B", "C");
        last.Rows.Select(r => r.ItemCd[m.Key.Length..]).Should().Equal("D");
        past.Rows.Should().BeEmpty();
        new[] { first.Total, last.Total, past.Total }.Should().Equal(4, 4, 4);
    }

    [DatabaseFact, Trait("Id", "MM-UT-651")]
    public async Task AnotherCompany_ReadsNoneOfTheItems()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m, "A");
        await OnHandAsync(tx, item, m.Main, 3m);
        var other = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('IL-KR', 'Item list KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);

        var rows = await Repository.FindAsync(Filter(m, null, StockViewOption.All, "Y", null, 2000, "INVENTORY"), other, tx, None);

        rows.Should().BeEmpty();
    }

    private sealed record Masters(string Key, string ItemClass, long Main, long Consign, long Customer, long NoTax);

    // A new item class, the default and consignment warehouses, a customer and the tax code NONE
    private static async Task<Masters> MastersAsync(IDbTransaction tx)
    {
        var key = "IL" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long Main, long Consign, long Customer, long NoTax)>(
            """
            WITH c AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES ('Customer ' || @key, 't', 't') RETURNING id)
            SELECT (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM bc_warehouse WHERE warehouse_code = 'CONSIGN'),
                   (SELECT id FROM c), (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE')
            """,
            new { key }, tx);
        return new Masters(key, "C" + key, ids.Main, ids.Consign, ids.Customer, ids.NoTax);
    }

    private static async Task<long> ItemAsync(
        IDbTransaction tx, Masters m, string suffix, string type = "INVENTORY", string validFlag = "Y", string? location = null,
        string? upcCode = null, decimal? salesPrice = null, decimal? fobPrice = null, decimal? reorderPoint = null)
    {
        var item = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, location, upc_code, so_usd_prc, usd_prc, reorder_point, created_by,
                                 updated_by)
            VALUES (@cd, 'List item', @type, @cls, @validFlag, @location, @upcCode, @salesPrice, @fobPrice, @reorderPoint, 't', 't') RETURNING id
            """,
            new { cd = m.Key + suffix, type, cls = m.ItemClass, validFlag, location, upcCode, salesPrice, fobPrice, reorderPoint }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Main, @Consign", "@Item"), new { m.Main, m.Consign, Item = item }, tx);
        return item;
    }

    private static Task<int> OnHandAsync(IDbTransaction tx, long item, long warehouse, decimal qty) =>
        tx.Connection!.ExecuteAsync(
            $"""
            INSERT INTO mm_onhand (item_id, warehouse_id, location_id, lot_id, onhand_qty, created_by, updated_by)
            VALUES (@item, @warehouse, {StarKeys.Location("@warehouse")}, {StarKeys.Lot("@item")}, @qty, 't', 't')
            """,
            new { item, warehouse, qty }, tx);

    private static ItemListFilter Filter(
        Masters m, long? warehouseId, StockViewOption option, string? valid, string? itemCdPrefix, int rows, string itemType) =>
        new(itemType, m.ItemClass, itemCdPrefix, valid, ItemStockListRules.RangeOf(option), warehouseId, rows, Month.From, Month.To);

    private Task<IReadOnlyList<ItemStockListRow>> RowsAsync(
        IDbTransaction tx, Masters m, long? warehouseId, StockViewOption option = StockViewOption.All, string? valid = "Y",
        string? itemCdPrefix = null, int rows = 2000, string itemType = "INVENTORY") =>
        Repository.FindAsync(Filter(m, warehouseId, option, valid, itemCdPrefix, rows, itemType), db.Company.CompanyId, tx, None);

    // An invoice or Credit Memo of one line of that qty in the warehouse; Credit Memo qty is stored negative (SD-BR-201)
    private static Task<int> InvoiceAsync(
        IDbTransaction tx, Masters m, long item, long warehouse, string type, string status, DateOnly date, decimal qty) =>
        tx.Connection!.ExecuteAsync(
            $"""
            WITH d AS (INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                                     warehouse_id, business_place_id, created_by, updated_by)
                       SELECT @no, @customer, @date, 0, 0, @type, @status, 'USD', 1, @warehouse, id, 't', 't'
                       FROM bc_business_place WHERE is_default RETURNING id)
            INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, dn_qty, dn_prc, dn_amt, supply_amt, warehouse_id, location_id,
                                               lot_id, tax_code_id, created_by, updated_by)
            SELECT id, 1, @item, @qty, 1, @qty, @qty, @warehouse, {StarKeys.Location("@warehouse")}, {StarKeys.Lot("@item")}, @noTax, 't', 't'
            FROM d
            """,
            new
            {
                no = "IL" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                customer = m.Customer,
                date,
                type,
                status,
                warehouse,
                item,
                qty,
                noTax = m.NoTax,
            },
            tx);
}
