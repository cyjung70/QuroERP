using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm.Reports;

/// <summary>
/// Inventory statement reads on real PostgreSQL (MM-UC-014, MM-UC-015, TASK-MM-022). Each test makes items of its own item class,
/// posts their stock with the inventory service and writes invoices in one transaction that is rolled back, then reads the statement
/// rows with the repository and the rules the service uses.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class InventoryStatementRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly DateOnly MonthStart = new(Today.Year, Today.Month, 1);

    // A day of the month before the report date's month
    private static readonly DateOnly LastMonth = MonthStart.AddDays(-3);

    private InventoryService Inventory => new(
        db.Get<IInventoryRepository>(), db.Get<IInventorySettingRepository>(), db.Get<ISetComponentRepository>(),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), db.Get<ICompanyReferenceRepository>(), db.Company);

    private IInventoryStatementRepository Repository => db.Get<IInventoryStatementRepository>();

    [DatabaseFact, Trait("Id", "MM-UC-014-T03"), Trait("Id", "MM-UT-657"), Trait("Id", "MM-UT-659"), Trait("Rule", "MM-BR-657"),
     Trait("Rule", "MM-BR-659")]
    public async Task Today_PutsAVendorReturnInOther_NetsAReversal_AndTheClosingIsTheOnHandOfEachWarehouse()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m, "A", fobPrice: 4m);
        await PostAsync(tx, new("GR", LastMonth, item, m.Main, 10m, 2m));
        await PostAsync(tx, new("GR", Today, item, m.Main, 5m, 2m));
        await PostAsync(tx, new("DN", Today, item, m.Main, -3m));
        await PostAsync(tx, new("VR", Today, item, m.Main, -1m, 2m));
        await PostAsync(tx, new("UR", Today, item, m.Main, 2m, 2m));
        await PostAsync(tx, new("TR", Today, item, m.Main, -1m));
        await PostAsync(tx, new("TR", Today, item, m.Consign, 1m));
        var undone = await PostAsync(tx, new("DN", Today, item, m.Main, -2m));
        await Inventory.ReverseAsync([.. undone.Select(u => u.Id)], Today, "kim", tx, None);

        var all = await RowsAsync(tx, m, detail: true, warehouseId: null);
        var main = await RowsAsync(tx, m, detail: true, warehouseId: m.Main);

        (all.Single().CarryOverQty, all.Single().PurchaseQty, all.Single().SalesQty, all.Single().DiffQty, all.Single().OnhandQty)
            .Should().Be((10m, 5m, 3m, 1m, 13m));
        (main.Single().PurchaseQty, main.Single().SalesQty, main.Single().DiffQty, main.Single().OnhandQty).Should().Be((5m, 3m, 0m, 12m));
        all.Single().OnhandQty.Should().Be(await OnHandAsync(tx, item, null));
        main.Single().OnhandQty.Should().Be(await OnHandAsync(tx, item, m.Main));
        all.Single().FobAmt.Should().Be(52m);
        main.Single().FobAmt.Should().Be(48m);

        // The stock amount is the item's, whatever the warehouse (decision of TASK-MM-022)
        var amount = await tx.Connection!.QuerySingleAsync<decimal>(
            "SELECT sum(amount) FROM mm_goods_movement WHERE item_id = @item", new { item }, tx);
        (all.Single().StockAmt, main.Single().StockAmt).Should().Be((amount, amount));
    }

    [DatabaseFact, Trait("Id", "MM-UC-015-T03"), Trait("Id", "MM-UT-658"), Trait("Rule", "MM-BR-658"), Trait("Rule", "MM-BR-657")]
    public async Task Detail_ShowsTheItemsOfTheClassByCodePrefix_AndTheSummaryAddsThemUp()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var first = await ItemAsync(tx, m, "A1");
        var second = await ItemAsync(tx, m, "A2");
        var other = await ItemAsync(tx, m, "B1");
        await PostAsync(tx, new("GR", Today, first, m.Main, 4m, 1m));
        await PostAsync(tx, new("GR", Today, second, m.Main, 6m, 1m));
        await PostAsync(tx, new("GR", Today, other, m.Main, 1m, 1m));
        await ItemAsync(tx, m, "A3");

        var detail = await RowsAsync(tx, m, detail: true, warehouseId: null, itemCdPrefix: m.Key + "A");
        var summary = await RowsAsync(tx, m, detail: false, warehouseId: null);

        detail.Select(r => (r.ItemCd, r.PurchaseQty)).Should().Equal((m.Key + "A1", 4m), (m.Key + "A2", 6m));
        summary.Select(r => (r.ItemClass, r.ItemCd, r.PurchaseQty, r.OnhandQty)).Should().Equal((m.ItemClass, (string?)null, 11m, 11m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-014-T03"), Trait("Id", "MM-UT-604"), Trait("Rule", "MM-BR-604"), Trait("Rule", "MM-BR-657")]
    public async Task Opening_IsTheLastClosedMonthsClosingPlusTheMovementsAfterIt()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m, "A");
        await PostAsync(tx, new("GR", LastMonth, item, m.Main, 2m, 5m));
        // Two months back is closed: its closing rows are the base, and a movement of that month is not counted again
        var closedEnd = MonthStart.AddMonths(-1).AddDays(-1);
        await PostAsync(tx, new("GR", closedEnd, item, m.Main, 99m, 1m));
        var closed = closedEnd.ToString("yyyyMM", System.Globalization.CultureInfo.InvariantCulture);
        await tx.Connection!.ExecuteAsync(
            """
            UPDATE bc_company SET close_year_month = @closed WHERE id = @company;
            INSERT INTO mm_monthly_inventory (year_month, item_id, warehouse_id, bal_qty, bal_amt, created_by, updated_by)
            VALUES (@closed, @item, @main, 7, 70, 't', 't');
            """,
            new { closed, company = db.Company.CompanyId, item, main = m.Main }, tx);

        var row = (await RowsAsync(tx, m, detail: true, warehouseId: null)).Single();

        (row.CarryOverQty, row.OnhandQty, row.StockAmt).Should().Be((9m, 9m, 80m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-014-T03"), Trait("Id", "MM-UT-657"), Trait("Rule", "MM-BR-657")]
    public async Task SalesAmount_IsThePeriodsInvoicesInTheBaseCurrency_WithoutVoid_AndCreditMemosNegative()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m, "A");
        await InvoiceAsync(tx, m, item, "IV", "OP", Today, 2m, 10m);
        await InvoiceAsync(tx, m, item, "CM", "OP", Today, 1m, -4m);
        await InvoiceAsync(tx, m, item, "IV", "VO", Today, 1m, 50m);
        await InvoiceAsync(tx, m, item, "IV", "OP", LastMonth, 1m, 30m);

        var row = (await RowsAsync(tx, m, detail: true, warehouseId: null)).Single();

        row.SalesAmt.Should().Be(16m);
    }

    [DatabaseFact, Trait("Id", "MM-UT-657")]
    public async Task AnotherCompany_ReadsNoneOfTheItems()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m, "A");
        await PostAsync(tx, new("GR", Today, item, m.Main, 3m, 1m));
        var other = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('IS-KR', 'Statement KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);

        var (items, movements) = await Repository.FindAsync(
            new InventoryStatementFilter(null, m.ItemClass, null, null, null), InventoryStatementPeriod.Of(Today, null), other, tx, None);

        items.Should().BeEmpty();
        movements.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UC-015-T03"), Trait("Rule", "MM-BR-658")]
    public async Task Detail_WithoutAnItemClass_IsABadRequest()
    {
        var service = new InventoryStatementService(Repository, db.Get<IUnitOfWorkFactory>(), db.Company, new FixedClock());

        var act = () => service.DetailAsync(new InventoryStatementQuery { ItemClass = " " }, None);

        var error = (await act.Should().ThrowAsync<BadRequestException>()).Which;
        error.Code.Should().Be("Common-E-005");
    }

    [Fact, Trait("Id", "MM-UC-014-T02"), Trait("Rule", "MM-BR-657")]
    public void ReportDate_WithoutOne_IsTodayInTheCompanyTimeZone()
    {
        var service = new InventoryStatementService(Repository, db.Get<IUnitOfWorkFactory>(), db.Company, new FixedClock());

        service.ReportDateOf(new InventoryStatementQuery()).Should().Be(FixedClock.Day);
        service.ReportDateOf(new InventoryStatementQuery { CurDt = Today }).Should().Be(Today);
    }

    private sealed record Masters(string Key, string ItemClass, long Main, long Consign, long Customer, long NoTax);

    // A new item class, the default and consignment warehouses, a customer and the tax code NONE
    private static async Task<Masters> MastersAsync(IDbTransaction tx)
    {
        var key = "IS" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long Main, long Consign, long Customer, long NoTax)>(
            """
            WITH c AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES ('Customer ' || @key, 't', 't') RETURNING id)
            SELECT (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM bc_warehouse WHERE warehouse_code = 'CONSIGN'),
                   (SELECT id FROM c), (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE')
            """,
            new { key }, tx);
        return new Masters(key, "C" + key, ids.Main, ids.Consign, ids.Customer, ids.NoTax);
    }

    private static async Task<long> ItemAsync(IDbTransaction tx, Masters m, string suffix, decimal? fobPrice = null)
    {
        var item = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, usd_prc, created_by, updated_by)
            VALUES (@cd, 'Statement item', 'INVENTORY', @cls, 'Y', @fobPrice, 't', 't') RETURNING id
            """,
            new { cd = m.Key + suffix, cls = m.ItemClass, fobPrice }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Main, @Consign", "@Item"), new { m.Main, m.Consign, Item = item }, tx);
        return item;
    }

    private async Task<IReadOnlyList<GoodsMovement>> PostAsync(IDbTransaction tx, StockMovementRequest request) =>
        await Inventory.PostAsync([request with { RefKey = "IS-" + Guid.NewGuid().ToString("N")[..8], RefSeq = 1 }], "kim", tx, None);

    private async Task<IReadOnlyList<InventoryStatementRow>> RowsAsync(
        IDbTransaction tx, Masters m, bool detail, long? warehouseId, string? itemCdPrefix = null)
    {
        var closeYearMonth = await Repository.FindCloseYearMonthAsync(db.Company.CompanyId, tx, None);
        var (items, movements) = await Repository.FindAsync(
            new InventoryStatementFilter(null, m.ItemClass, "Y", warehouseId, itemCdPrefix), InventoryStatementPeriod.Of(Today, closeYearMonth),
            db.Company.CompanyId, tx, None);
        return InventoryStatementRules.Build(items, movements, detail);
    }

    private static Task<decimal> OnHandAsync(IDbTransaction tx, long item, long? warehouse) =>
        tx.Connection!.QuerySingleAsync<decimal>(
            "SELECT coalesce(sum(onhand_qty), 0) FROM mm_onhand WHERE item_id = @item AND (@warehouse::bigint IS NULL OR warehouse_id = @warehouse)",
            new { item, warehouse }, tx);

    // An invoice or Credit Memo of one line with that supply amount; Credit Memo amounts are stored negative (SD-BR-201)
    private static Task<int> InvoiceAsync(
        IDbTransaction tx, Masters m, long item, string type, string status, DateOnly date, decimal rate, decimal supply) =>
        tx.Connection!.ExecuteAsync(
            $"""
            WITH d AS (INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                                     warehouse_id, business_place_id, created_by, updated_by)
                       SELECT @no, @customer, @date, @supply, @supply, @type, @status, 'USD', @rate, @main, id, 't', 't'
                       FROM bc_business_place WHERE is_default RETURNING id)
            INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, dn_qty, dn_prc, dn_amt, supply_amt, warehouse_id, location_id,
                                               lot_id, tax_code_id, created_by, updated_by)
            SELECT id, 1, @item, 1, @supply, @supply, @supply, @main, {StarKeys.Location("@main")},
                   (SELECT id FROM mm_lot WHERE item_id = @item AND lot_no = '*'), @noTax, 't', 't' FROM d
            """,
            new
            {
                no = "IS" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                customer = m.Customer,
                date,
                supply,
                type,
                status,
                rate,
                main = m.Main,
                item,
                noTax = m.NoTax,
            },
            tx);

    private sealed class FixedClock : IBusinessClock
    {
        public static readonly DateOnly Day = new(2026, 11, 10);

        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => Day;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }
}
