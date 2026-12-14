using System.Data;
using System.Globalization;
using Dapper;
using FluentAssertions;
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
/// Stock reconciliation reads on real PostgreSQL (MM-UC-019, TASK-MM-029). Each test makes its own item, posts its stock with the
/// inventory service in one transaction that is rolled back, changes the stock tables directly where a test needs a difference and
/// reads the rows with the repository and the rules the service uses.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class StockReconciliationRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly DateOnly MonthStart = new(Today.Year, Today.Month, 1);

    private InventoryService Inventory => new(
        db.Get<IInventoryRepository>(), db.Get<IInventorySettingRepository>(), db.Get<ISetComponentRepository>(),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), db.Get<ICompanyReferenceRepository>(), db.Company);

    private IStockReconciliationRepository Repository => db.Get<IStockReconciliationRepository>();

    [DatabaseFact, Trait("Id", "MM-UC-019-T01"), Trait("Id", "MM-UT-605"), Trait("Rule", "MM-BR-605")]
    public async Task PostedStock_MatchesTheLedger_SoThereIsNoDifference()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m);
        await PostAsync(tx, new("GR", Today, item, m.Main, 10m, 2m));
        await PostAsync(tx, new("DN", Today, item, m.Main, -3m));
        await PostAsync(tx, new("GR", Today, item, m.Consign, 4m, 2m));

        var all = await RowsAsync(tx, item, null, onlyDifferences: false);

        (await RowsAsync(tx, item, null, onlyDifferences: true)).Should().BeEmpty();
        all.Select(r => (r.Kind, r.WarehouseId, r.OnhandQty, r.LedgerQty, r.DiffQty)).Should().BeEquivalentTo(new[]
        {
            (StockReconciliationRules.WarehouseKind, (long?)m.Main, 7m, 7m, 0m),
            (StockReconciliationRules.WarehouseKind, (long?)m.Consign, 4m, 4m, 0m),
            (StockReconciliationRules.ItemKind, (long?)null, 11m, 11m, 0m),
        });
    }

    [DatabaseFact, Trait("Id", "MM-UC-019-T02"), Trait("Id", "MM-UT-605"), Trait("Rule", "MM-BR-605")]
    public async Task OnHandChangedDirectly_ShowsTheWarehouseDifference_AndOnlyThatWarehouseWithItsCondition()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m);
        await PostAsync(tx, new("GR", Today, item, m.Main, 5m, 1m));
        await PostAsync(tx, new("GR", Today, item, m.Consign, 2m, 1m));
        // Both the key and the item total change, as a direct fix of the stock tables would leave them
        await tx.Connection!.ExecuteAsync(
            """
            UPDATE mm_onhand SET onhand_qty = onhand_qty + 3 WHERE item_id = @item AND warehouse_id = @main;
            UPDATE bc_item SET onhand_qty = onhand_qty + 3 WHERE id = @item;
            """,
            new { item, main = m.Main }, tx);

        var rows = await RowsAsync(tx, item, null, onlyDifferences: true);
        var consign = await RowsAsync(tx, item, m.Consign, onlyDifferences: true);

        rows.Select(r => (r.Kind, r.WarehouseId, r.OnhandQty, r.LedgerQty, r.DiffQty))
            .Should().Equal((StockReconciliationRules.WarehouseKind, (long?)m.Main, 8m, 5m, 3m));
        consign.Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "MM-UC-019-T03"), Trait("Id", "MM-UT-605"), Trait("Rule", "MM-BR-605")]
    public async Task ItemOnHandChangedDirectly_ShowsTheItemRow_AgainstTheSumOfEveryWarehouse()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m);
        await PostAsync(tx, new("GR", Today, item, m.Main, 5m, 1m));
        await PostAsync(tx, new("GR", Today, item, m.Consign, 2m, 1m));
        await tx.Connection!.ExecuteAsync("UPDATE bc_item SET onhand_qty = 6 WHERE id = @item", new { item }, tx);

        var rows = await RowsAsync(tx, item, m.Consign, onlyDifferences: true);

        rows.Select(r => (r.Kind, r.WarehouseId, r.OnhandQty, r.LedgerQty, r.DiffQty))
            .Should().Equal((StockReconciliationRules.ItemKind, (long?)null, 6m, 7m, -1m));
    }

    [DatabaseFact, Trait("Id", "MM-UT-604"), Trait("Id", "MM-UT-605"), Trait("Rule", "MM-BR-604"), Trait("Rule", "MM-BR-605")]
    public async Task LedgerBalance_IsTheLastClosedMonthsClosingPlusTheMovementsAfterIt()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m);
        await PostAsync(tx, new("GR", MonthStart.AddDays(-3), item, m.Main, 2m, 5m));
        // Two months back is closed with a closing of 7: its own movement (99) is not counted again
        var closedEnd = MonthStart.AddMonths(-1).AddDays(-1);
        await PostAsync(tx, new("GR", closedEnd, item, m.Main, 99m, 1m));
        var closed = closedEnd.ToString("yyyyMM", CultureInfo.InvariantCulture);
        await tx.Connection!.ExecuteAsync(
            """
            UPDATE bc_company SET close_year_month = @closed WHERE id = @company;
            INSERT INTO mm_monthly_inventory (year_month, item_id, warehouse_id, bal_qty, bal_amt, created_by, updated_by)
            VALUES (@closed, @item, @main, 7, 70, 't', 't');
            """,
            new { closed, company = db.Company.CompanyId, item, main = m.Main }, tx);

        var row = (await RowsAsync(tx, item, m.Main, onlyDifferences: false)).First(r => r.Kind == StockReconciliationRules.WarehouseKind);

        (row.OnhandQty, row.LedgerQty, row.DiffQty).Should().Be((101m, 9m, 92m));
    }

    [DatabaseFact, Trait("Id", "MM-UT-605")]
    public async Task AnotherCompany_ReadsNoneOfTheRows()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await MastersAsync(tx);
        var item = await ItemAsync(tx, m);
        await PostAsync(tx, new("GR", Today, item, m.Main, 3m, 1m));
        var other = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('SR-KR', 'Reconciliation KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);

        (await Repository.FindBalancesAsync(null, item, other, tx, None)).Should().BeEmpty();
        (await Repository.FindItemsAsync(null, item, other, tx, None)).Should().BeEmpty();
        (await Repository.FindItemCodeAsync(item, other, tx, None)).Should().BeNull();
    }

    [DatabaseFact, Trait("Id", "MM-UC-019-T02"), Trait("Rule", "MM-BR-605")]
    public async Task Service_ByDefault_ShowsOnlyTheDifferences()
    {
        var service = new StockReconciliationService(Repository, db.Get<IUnitOfWorkFactory>(), db.Company);

        var rows = await service.SearchAsync(new StockReconciliationQuery { ItemId = -1 }, None);

        new StockReconciliationQuery().OnlyDifferences.Should().BeTrue();
        rows.Should().BeEmpty();
    }

    private sealed record Masters(string Key, long Main, long Consign);

    // The default and consignment warehouses
    private static async Task<Masters> MastersAsync(IDbTransaction tx)
    {
        var key = "SR" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long Main, long Consign)>(
            """
            SELECT (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM bc_warehouse WHERE warehouse_code = 'CONSIGN')
            """,
            transaction: tx);
        return new Masters(key, ids.Main, ids.Consign);
    }

    private static async Task<long> ItemAsync(IDbTransaction tx, Masters m)
    {
        var item = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_item (item_cd, item_name, type, valid_flag, created_by, updated_by)
            VALUES (@cd, 'Reconciliation item', 'INVENTORY', 'Y', 't', 't') RETURNING id
            """,
            new { cd = m.Key }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Main, @Consign", "@Item"), new { m.Main, m.Consign, Item = item }, tx);
        return item;
    }

    private async Task PostAsync(IDbTransaction tx, StockMovementRequest request) =>
        await Inventory.PostAsync([request with { RefKey = "SR-" + Guid.NewGuid().ToString("N")[..8], RefSeq = 1 }], "kim", tx, None);

    private async Task<IReadOnlyList<StockReconciliationRow>> RowsAsync(IDbTransaction tx, long item, long? warehouseId, bool onlyDifferences)
    {
        var balances = await Repository.FindBalancesAsync(warehouseId, item, db.Company.CompanyId, tx, None);
        var items = await Repository.FindItemsAsync(warehouseId, item, db.Company.CompanyId, tx, None);
        return StockReconciliationRules.Build(balances, items, onlyDifferences);
    }
}
