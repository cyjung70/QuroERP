using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Common;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Contracts.Mm.Inventory;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm.Inventory;

/// <summary>Own schema for the closing tests: a closing reads every item of the company, so no other test may add stock to it.</summary>
[CollectionDefinition(Name)]
public sealed class InventoryClosingSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "InventoryClosingSchema";
}

/// <summary>
/// The inventory month closing on real PostgreSQL (MM-UC-008, TASK-MM-015): the SQL of the calculation, the confirm with an edited
/// adjustment, the later moving average and the cancel. Without a company country the base currency is USD (2 decimals) and MM prices
/// have 4 decimals. Today is 2026-11-10, so October can be closed.
/// </summary>
[Collection(InventoryClosingSchemaDefinition.Name)]
public class InventoryClosingRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    private InventoryService Inventory => new(
        db.Get<IInventoryRepository>(), db.Get<IInventorySettingRepository>(), db.Get<ISetComponentRepository>(),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), db.Get<ICompanyReferenceRepository>(), db.Company);

    private InventoryClosingService Service => new(
        db.Get<IInventoryClosingRepository>(), db.Get<IInventorySettingRepository>(),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), new FixedClock(), db.Get<IUnitOfWorkFactory>(), db.Company,
        db.Publisher());

    // October: 10 at 10 in the main warehouse, 4 issued, 10 at 13 in the second, 2 moved back to the main one; November: 6 issued
    [DatabaseFact, Trait("Id", "MM-UC-008-T01"), Trait("Id", "MM-UC-008-T02"), Trait("Id", "MM-UT-418"), Trait("Id", "MM-UT-421"),
     Trait("Id", "MM-UT-413"), Trait("Id", "MM-UT-403"), Trait("Rule", "MM-BR-418"), Trait("Rule", "MM-BR-421"), Trait("Rule", "MM-BR-413"),
     Trait("Rule", "MM-BR-403"), Trait("Rule", "MM-BR-408")]
    public async Task Calculate_Close_WithAnEditedAdjustment_ThenCancel()
    {
        await ExecuteAsync("UPDATE mm_inventory_setting SET negative_stock_mode = 'DENY', allow_cost_adjustment_edit = true");
        var (item, main, second) = await MastersAsync();
        await PostAsync(new StockMovementRequest("GR", new DateOnly(2026, 10, 1), item, main, 10, 10, "GR-T", 1));
        await PostAsync(new StockMovementRequest("GI", new DateOnly(2026, 10, 2), item, main, -4, RefKey: "GI-T", RefSeq: 1));
        await PostAsync(new StockMovementRequest("GR", new DateOnly(2026, 10, 3), item, second, 10, 13, "GR-T", 2));
        await PostAsync(new StockMovementRequest("TR", new DateOnly(2026, 10, 4), item, second, -2, RefKey: "TR-T", RefSeq: 1));
        await PostAsync(new StockMovementRequest("TR", new DateOnly(2026, 10, 4), item, main, 2, 11.875m, "TR-T", 1));
        await PostAsync(new StockMovementRequest("GI", new DateOnly(2026, 11, 5), item, main, -6, RefKey: "GI-T", RefSeq: 2));

        (await Service.GetAsync(None)).NextTargetMonth.Should().Be("2026-10");
        var first = await Service.CalculateAsync(new CalculateClosingRequest("2026-10"), "kim", None);
        first.AdjustNo.Should().Be("CA26100001");
        (await Service.GetCostAdjustmentAsync(first.CostAdjustmentId, None)).Lines.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            IssueQty = 4m,
            MovingAvgAmt = 40m,
            PeriodAvgPrc = 11.5m,
            PeriodAvgAmt = 46m,
            CalcAdjustAmt = 6m,
            EndingQty = 16m,
        });
        (await ScalarAsync<int>("SELECT count(*) FROM mm_goods_movement WHERE period_avg_prc IS NOT NULL")).Should().Be(0);

        // MM-UC-008-T01: a receipt after the calculation makes the confirm 409 MM-E-418
        await PostAsync(new StockMovementRequest("GR", new DateOnly(2026, 10, 20), item, main, 4, 12.5m, "GR-T", 3));
        var stale = () => Service.CloseAsync(new CloseInventoryRequest("2026-10", first.CostAdjustmentId), "lee", None);
        (await stale.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("MM-E-418");

        // (100 + 130 + 50) / 24 = 11.6667; 4 issued = 46.67, computed adjustment 6.67, edited to 10.67
        var second2 = await Service.CalculateAsync(new CalculateClosingRequest("2026-10"), "kim", None);
        var line = (await Service.GetCostAdjustmentAsync(second2.CostAdjustmentId, None)).Lines.Single();
        line.CalcAdjustAmt.Should().Be(6.67m);
        await Service.UpdateLineAsync(
            second2.CostAdjustmentId, line.LineId, new UpdateCostAdjustmentLineRequest(10.67m, "freight", line.UpdatedAt), "kim", None);
        (await ScalarAsync<int>("SELECT count(*) FROM mm_cost_adjustment")).Should().Be(1, "the first DRAFT was replaced");

        var closed = await Service.CloseAsync(new CloseInventoryRequest("2026-10", second2.CostAdjustmentId), "lee", None);

        closed.Should().Be(new CloseInventoryResult("2026-10", second2.AdjustNo));
        (await ScalarAsync<string>("SELECT close_year_month FROM bc_company WHERE id = @Id", db.Company.CompanyId)).Should().Be("202611");
        // MM-UC-008-T02: main ends with 12, second with 8; the main warehouse keeps the 4 the edit took
        var rows = await QueryAsync<(long WarehouseId, decimal BalQty, decimal BalAmt, decimal PeriodAvgPrc)>(
            "SELECT warehouse_id, bal_qty, bal_amt, period_avg_prc FROM mm_monthly_inventory WHERE year_month = '202610' ORDER BY bal_qty DESC");
        rows.Select(r => (r.WarehouseId, r.BalQty)).Should().Equal((main, 12m), (second, 8m));
        rows.Sum(r => r.BalAmt).Should().Be(280m - 46.67m - 4m);
        rows.Should().OnlyContain(r => r.PeriodAvgPrc == 11.6667m);
        (await ScalarAsync<decimal>("SELECT period_avg_amt FROM mm_goods_movement WHERE ref_key = 'GI-T' AND ref_seq = 1")).Should().Be(-46.67m);
        (await Service.GetCostAdjustmentAsync(second2.CostAdjustmentId, None)).Should().BeEquivalentTo(new { Status = "CONFIRMED", ConfirmedBy = "lee" });
        (await ScalarAsync<long>("SELECT diff_warehouse_id FROM mm_cost_adjustment_line")).Should().Be(main);
        // MM-BR-413: November starts at 20 for 229.33
        (await ScalarAsync<decimal>("SELECT amount FROM mm_goods_movement WHERE ref_key = 'GI-T' AND ref_seq = 2")).Should().Be(-6m * 11.4665m);
        (await QueryAsync<(decimal, decimal)>("SELECT stk_val, mvg_cost FROM bc_item WHERE id = @Id", item)).Single()
            .Should().Be((229.33m - 68.799m, 11.4665m));

        var reopened = await Service.CancelAsync(new CancelClosingRequest("2026-10"), "park", None);

        reopened.ReopenedMonth.Should().Be("2026-10");
        (await ScalarAsync<string?>("SELECT close_year_month FROM bc_company WHERE id = @Id", db.Company.CompanyId)).Should().BeNull();
        (await ScalarAsync<int>("SELECT count(*) FROM mm_monthly_inventory")).Should().Be(0);
        (await ScalarAsync<int>("SELECT count(*) FROM mm_goods_movement WHERE period_avg_prc IS NOT NULL OR period_avg_amt IS NOT NULL")).Should().Be(0);
        (await ScalarAsync<string>("SELECT status FROM mm_cost_adjustment")).Should().Be("CANCELLED");
        // The moving average again from the start in date order: 240 / 20 = 12 before the November issue
        (await ScalarAsync<decimal>("SELECT amount FROM mm_goods_movement WHERE ref_key = 'GI-T' AND ref_seq = 2")).Should().Be(-72m);
        (await QueryAsync<(decimal, decimal)>("SELECT stk_val, mvg_cost FROM bc_item WHERE id = @Id", item)).Single().Should().Be((168m, 12m));
    }

    private async Task<(long Item, long Main, long Second)> MastersAsync()
    {
        var key = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var ids = await connection.QuerySingleAsync<(long Item, long Main, long Second)>(
            """
            WITH i AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('C' || @Key, 'Closing item', 'INVENTORY', 't', 't') RETURNING id),
                 w AS (INSERT INTO bc_warehouse (warehouse_code, warehouse_name, business_place_id, created_by, updated_by)
                       VALUES ('W' || @Key, 'Second', (SELECT id FROM bc_business_place WHERE is_default), 't', 't') RETURNING id)
            SELECT (SELECT id FROM i), (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM w)
            """,
            new { Key = key });
        await connection.ExecuteAsync(StarKeys.Ensure("@Main, @Second", "@Item"), new { ids.Main, ids.Second, ids.Item });
        return ids;
    }

    private async Task PostAsync(StockMovementRequest request)
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        await Inventory.PostAsync([request], "kim", uow.Transaction, None);
        await uow.CommitAsync(None);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(sql);
    }

    private async Task<T> ScalarAsync<T>(string sql, long id = 0)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return (await connection.QueryAsync<T>(sql, new { Id = id })).Single();
    }

    private async Task<List<T>> QueryAsync<T>(string sql, long id = 0)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return [.. await connection.QueryAsync<T>(sql, new { Id = id })];
    }

    private sealed class FixedClock : IBusinessClock
    {
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => new(2026, 11, 10);

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }
}
