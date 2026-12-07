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
/// Inventory aging reads on real PostgreSQL (MM-UC-012, MM-UC-013, TASK-MM-020). Each test makes items of its own item class and
/// posts their stock with the inventory service in one transaction that is rolled back, then reads the aging rows with the
/// repository and the rules the service uses.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class InventoryAgingRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly DateOnly MonthStart = new(Today.Year, Today.Month, 1);

    private InventoryService Inventory => new(
        db.Get<IInventoryRepository>(), db.Get<IInventorySettingRepository>(), db.Get<ISetComponentRepository>(),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), db.Get<ICompanyReferenceRepository>(), db.Company);

    private IInventoryAgingRepository Repository => db.Get<IInventoryAgingRepository>();

    [DatabaseFact, Trait("Id", "MM-UC-012-T03"), Trait("Id", "MM-UT-655"), Trait("Id", "MM-UT-659"), Trait("Rule", "MM-BR-655"),
     Trait("Rule", "MM-BR-659")]
    public async Task Today_PutsTheOnHandOfEachWarehouseInTheTermOfItsLastDelivery_WithoutAReversedOne()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m, "A");
        await PostAsync(tx, new("GR", Today.AddDays(-100), item, m.Main, 20m, 1m));
        await PostAsync(tx, new("GR", Today.AddDays(-100), item, m.Consign, 5m, 1m));
        await PostAsync(tx, new("DN", Today.AddDays(-40), item, m.Main, -3m));
        await PostAsync(tx, new("DN", Today.AddDays(-20), item, m.Consign, -1m));
        // The last delivery of the main warehouse is reversed: its delivery 40 days ago counts
        var undone = await PostAsync(tx, new("DN", Today.AddDays(-5), item, m.Main, -2m));
        await Inventory.ReverseAsync([.. undone.Select(u => u.Id)], Today, "kim", tx, None);

        var all = (await RowsAsync(tx, m, detail: true, warehouseId: null)).Single();
        var main = (await RowsAsync(tx, m, detail: true, warehouseId: m.Main)).Single();

        // All warehouses: last delivery 20 days ago (16~30); the main warehouse alone: 40 days ago (31~45)
        all.Term2Qty.Should().Be(21m);
        main.Term3Qty.Should().Be(17m);
        all.Terms.Sum().Should().Be(await OnHandAsync(tx, item, null));
        main.Terms.Sum().Should().Be(await OnHandAsync(tx, item, m.Main));
    }

    [DatabaseFact, Trait("Id", "MM-UC-012-T03"), Trait("Id", "MM-UT-655"), Trait("Rule", "MM-BR-655"), Trait("Rule", "MM-BR-604")]
    public async Task APastReportDate_UsesTheBalanceAndTheDeliveriesUpToThatDate()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m, "A");
        var never = await ItemAsync(tx, m, "B");
        await PostAsync(tx, new("GR", Today.AddDays(-30), item, m.Main, 10m, 1m));
        await PostAsync(tx, new("GR", Today.AddDays(-30), never, m.Main, 4m, 1m));
        // 17 days before the report date: 16~30
        await PostAsync(tx, new("DN", Today.AddDays(-27), item, m.Main, -2m));
        await PostAsync(tx, new("DN", Today, item, m.Main, -3m));

        var rows = await RowsAsync(tx, m, detail: true, warehouseId: null, reportDate: Today.AddDays(-10));

        rows.Select(r => (r.ItemCd, r.Term1Qty, r.Term2Qty, r.Term6Qty)).Should().Equal(
            (m.Key + "A", 0m, 8m, 0m), (m.Key + "B", 0m, 0m, 4m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-012-T03"), Trait("Id", "MM-UT-604"), Trait("Rule", "MM-BR-604")]
    public async Task Balance_IsTheLastClosedMonthsClosingPlusTheMovementsAfterIt()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m, "A");
        await PostAsync(tx, new("GR", MonthStart.AddDays(-3), item, m.Main, 2m, 5m));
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

        row.Term6Qty.Should().Be(9m);
    }

    [DatabaseFact, Trait("Id", "MM-UC-013-T03"), Trait("Id", "MM-UT-656"), Trait("Rule", "MM-BR-656")]
    public async Task Detail_ShowsTheItemsOfTheClass_TheSummaryAddsThemUp_AndAKitIsLeftOut()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var first = await ItemAsync(tx, m, "A1");
        var second = await ItemAsync(tx, m, "A2");
        await PostAsync(tx, new("GR", Today, first, m.Main, 4m, 1m));
        await PostAsync(tx, new("GR", Today, second, m.Main, 6m, 1m));
        await PostAsync(tx, new("DN", Today, second, m.Main, -1m));
        await tx.Connection!.ExecuteAsync(
            "INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, created_by, updated_by) VALUES (@cd, 'Kit', 'KIT', @cls, 'Y', 't', 't')",
            new { cd = m.Key + "K", cls = m.ItemClass }, tx);

        var items = await Repository.FindAsync(
            new InventoryAgingFilter(m.ItemClass, null), InventoryStatementPeriod.Of(Today, null), db.Company.CompanyId, tx, None);
        var detail = InventoryAgingRules.Build(items, Today, 15, detail: true);
        var summary = InventoryAgingRules.Build(items, Today, 15, detail: false);

        items.Select(i => i.ItemCd).Should().NotContain(m.Key + "K");
        detail.Select(r => (r.ItemCd, r.Term1Qty, r.Term6Qty)).Should().Equal((m.Key + "A1", 0m, 4m), (m.Key + "A2", 5m, 0m));
        summary.Select(r => (r.ItemClass, r.ItemCd, r.Term1Qty, r.Term6Qty)).Should().Equal((m.ItemClass, (string?)null, 5m, 4m));
    }

    [DatabaseFact, Trait("Id", "MM-UT-655")]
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
            VALUES ('IA-KR', 'Aging KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);

        var items = await Repository.FindAsync(
            new InventoryAgingFilter(m.ItemClass, null), InventoryStatementPeriod.Of(Today, null), other, tx, None);

        items.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UC-013-T03"), Trait("Rule", "MM-BR-656")]
    public async Task Detail_WithoutAnItemClass_IsABadRequest()
    {
        var service = new InventoryAgingService(Repository, db.Get<IUnitOfWorkFactory>(), db.Company, new FixedClock());

        var act = () => service.DetailAsync(new InventoryAgingQuery { ItemClass = " " }, None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("Common-E-005");
    }

    [Fact, Trait("Id", "MM-UC-012-T03"), Trait("Rule", "MM-BR-655")]
    public async Task TermsLessThanOne_IsABadRequest()
    {
        var service = new InventoryAgingService(Repository, db.Get<IUnitOfWorkFactory>(), db.Company, new FixedClock());

        var act = () => service.SummaryAsync(new InventoryAgingQuery { Terms = 0 }, None);

        var error = (await act.Should().ThrowAsync<BadRequestException>()).Which;
        (error.Code, error.Args.Single()).Should().Be(("MM-E-655", (object)"1"));
    }

    [Fact, Trait("Id", "MM-UC-012-T02"), Trait("Rule", "MM-BR-655")]
    public void Conditions_WithoutValues_AreTodayInTheCompanyTimeZoneAnd15Days()
    {
        var service = new InventoryAgingService(Repository, db.Get<IUnitOfWorkFactory>(), db.Company, new FixedClock());

        service.ReportDateOf(new InventoryAgingQuery()).Should().Be(FixedClock.Day);
        service.ReportDateOf(new InventoryAgingQuery { CurDt = Today }).Should().Be(Today);
        InventoryAgingService.TermsOf(new InventoryAgingQuery()).Should().Be(15);
    }

    private sealed record Masters(string Key, string ItemClass, long Main, long Consign);

    // A new item class and the default and consignment warehouses
    private static async Task<Masters> MastersAsync(IDbTransaction tx)
    {
        var key = "IA" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long Main, long Consign)>(
            """
            SELECT (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM bc_warehouse WHERE warehouse_code = 'CONSIGN')
            """,
            transaction: tx);
        return new Masters(key, "C" + key, ids.Main, ids.Consign);
    }

    private static async Task<long> ItemAsync(IDbTransaction tx, Masters m, string suffix)
    {
        var item = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, created_by, updated_by)
            VALUES (@cd, 'Aging item', 'INVENTORY', @cls, 'Y', 't', 't') RETURNING id
            """,
            new { cd = m.Key + suffix, cls = m.ItemClass }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Main, @Consign", "@Item"), new { m.Main, m.Consign, Item = item }, tx);
        return item;
    }

    private async Task<IReadOnlyList<GoodsMovement>> PostAsync(IDbTransaction tx, StockMovementRequest request) =>
        await Inventory.PostAsync([request with { RefKey = "IA-" + Guid.NewGuid().ToString("N")[..8], RefSeq = 1 }], "kim", tx, None);

    private async Task<IReadOnlyList<InventoryAgingRow>> RowsAsync(
        IDbTransaction tx, Masters m, bool detail, long? warehouseId, DateOnly? reportDate = null)
    {
        var date = reportDate ?? Today;
        var closeYearMonth = await Repository.FindCloseYearMonthAsync(db.Company.CompanyId, tx, None);
        var items = await Repository.FindAsync(
            new InventoryAgingFilter(m.ItemClass, warehouseId), InventoryStatementPeriod.Of(date, closeYearMonth), db.Company.CompanyId, tx, None);
        return InventoryAgingRules.Build(items, date, 15, detail);
    }

    private static Task<decimal> OnHandAsync(IDbTransaction tx, long item, long? warehouse) =>
        tx.Connection!.QuerySingleAsync<decimal>(
            "SELECT coalesce(sum(onhand_qty), 0) FROM mm_onhand WHERE item_id = @item AND (@warehouse::bigint IS NULL OR warehouse_id = @warehouse)",
            new { item, warehouse }, tx);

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
