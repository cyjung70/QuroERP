using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.StockCounts;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.StockCounts;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.StockCounts;

/// <summary>Own schema for the stock count tests: the service commits, so its rows must not reach other test classes.</summary>
[CollectionDefinition(Name)]
public sealed class StockCountSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "StockCountSchema";
}

/// <summary>
/// Stock counts on real PostgreSQL (MM-UC-006, TASK-MM-011). Without a company the base currency is USD (2 decimals). Each test
/// makes its own items: a plain one, a Lot-managed one, a Location-managed one, a service and a Kit; it receives stock in the
/// default warehouse on <see cref="Day"/> and sets the negative stock mode it needs. Today is <see cref="Today"/>.
/// </summary>
[Collection(StockCountSchemaDefinition.Name)]
public class StockCountServiceTests(AuthSchemaFixture db)
{
    private const string Deny = "DENY";
    private const string AllowInMonth = "ALLOW_IN_MONTH";
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 11, 4);
    private static readonly DateOnly Fifth = new(2026, 11, 5);
    private static readonly DateOnly Eighth = new(2026, 11, 8);
    private static readonly DateOnly Today = new(2026, 11, 10);

    private StockCountService Service => new(
        db.Get<IStockCountRepository>(), db.Get<IInventoryRepository>(), db.Get<IWarehouseRepository>(), db.Get<ILocalizationRepository>(),
        new AnyCode(), Inventory, new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), new FixedClock(),
        db.Get<IUnitOfWorkFactory>(), db.Company, db.Publisher());

    private InventoryService Inventory => new(
        db.Get<IInventoryRepository>(), db.Get<IInventorySettingRepository>(), db.Get<ISetComponentRepository>(),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), db.Get<ICompanyReferenceRepository>(), db.Company);

    // Book 5 at 10 on the 4th; counting 7 receives 2 at the cost 10
    [DatabaseFact, Trait("Id", "MM-UC-006-T01"), Trait("Id", "MM-UT-302"), Trait("Id", "MM-UT-303"), Trait("Id", "MM-UT-308"),
     Trait("Rule", "MM-BR-302"), Trait("Rule", "MM-BR-303"), Trait("Rule", "MM-BR-308")]
    public async Task Create_NumbersTheCount_ReadsTheBook_AndReceivesAPositiveDifference()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);

        var dto = await Service.CreateAsync(Request(m, Day, new SaveStockCountLineRequest(m.Item, 7m)), "kim", None);

        dto.Header.CtNo.Should().MatchRegex(@"^CT2611\d{6}$");
        dto.Header.Should().BeEquivalentTo(new { CtDt = Day, WarehouseId = m.Main, LineCount = 1, DifAmt = 20m, Remarks = "Count" });
        dto.Lines.Select(l => (l.Seq, l.ItemId, l.LocationCode, l.LotNo, l.OldQty, l.OldAmt, l.NewQty, l.NewAmt, l.DifQty, l.DifAmt, l.Prc))
            .Should().Equal((1, m.Item, "*", "*", 5m, 50m, 7m, 70m, 2m, 20m, 10m));
        (await MovementsAsync(dto.Header.CtNo)).Should().Equal(("CT", Day, 2m, 20m));
        (await OnHandAsync(m.Item)).Should().Be(7m);
    }

    // MM-BR-302: the book is the stock at the end of the count date, not now. The 2 issued on the 8th do not count on the 5th
    [DatabaseFact, Trait("Id", "MM-UT-302"), Trait("Id", "MM-UT-303"), Trait("Id", "MM-UT-304"), Trait("Rule", "MM-BR-302"),
     Trait("Rule", "MM-BR-303"), Trait("Rule", "MM-BR-304")]
    public async Task Create_TheBookIsAtTheCountDate_ADecreaseIssues_AndALineWithoutADifferenceMovesNothing()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);
        await ReceiveAsync(m.LocItem, 3m, 4m);
        await IssueAsync(m.Item, 2m, Eighth);

        var dto = await Service.CreateAsync(
            Request(m, Fifth, new SaveStockCountLineRequest(m.Item, 4m), new SaveStockCountLineRequest(m.LocItem, 3m)), "kim", None);

        dto.Lines.Select(l => (l.ItemId, l.OldQty, l.NewQty, l.DifQty, l.DifAmt)).Should().Equal(
            (m.Item, 5m, 4m, -1m, -10m), (m.LocItem, 3m, 3m, 0m, 0m));
        (await MovementsAsync(dto.Header.CtNo)).Should().Equal(("CT", Fifth, -1m, -10m));
        (await OnHandAsync(m.Item), await OnHandAsync(m.LocItem)).Should().Be((2m, 3m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-006-T02"), Trait("Id", "MM-UC-006-T04"), Trait("Id", "MM-UT-307"), Trait("Rule", "MM-BR-307")]
    public async Task Update_ChangesTheRemarksOnly_AChangedLineOrDateIsMmE307_AndAStaleChangeIs409()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);
        var dto = await Service.CreateAsync(Request(m, Day, new SaveStockCountLineRequest(m.Item, 6m)), "kim", None);

        var asSaved = await Service.UpdateAsync(
            dto.Header.Id, Request(m, Day, new SaveStockCountLineRequest(m.Item, 6m)) with { Remarks = "Recounted", UpdatedAt = dto.Header.UpdatedAt },
            "kim", None);
        var remarksOnly = await Service.UpdateAsync(
            dto.Header.Id, new SaveStockCountRequest(null, null, "Shelf B", null, asSaved.Header.UpdatedAt), "kim", None);

        (asSaved.Header.Remarks, remarksOnly.Header.Remarks).Should().Be(("Recounted", "Shelf B"));
        remarksOnly.Lines.Should().BeEquivalentTo(dto.Lines);
        (await MovementsAsync(dto.Header.CtNo)).Should().HaveCount(1, "a remarks change posts nothing");
        foreach (var change in new[]
                 {
                     Request(m, Day, new SaveStockCountLineRequest(m.Item, 4m)),
                     Request(m, Day, new SaveStockCountLineRequest(m.Item, 6m), new SaveStockCountLineRequest(m.LocItem, 1m)),
                     Request(m, Fifth, new SaveStockCountLineRequest(m.Item, 6m)),
                     Request(m, Day, new SaveStockCountLineRequest(m.Item, 6m)) with { WarehouseId = m.Second },
                 })
        {
            var refused = () => Service.UpdateAsync(dto.Header.Id, change with { UpdatedAt = remarksOnly.Header.UpdatedAt }, "kim", None);
            var error = (await refused.Should().ThrowAsync<DomainException>()).Which;
            (error.Code, error.Args.Single()).Should().Be((StockCountRules.SavedCode, (object)dto.Header.CtNo));
        }
        var stale = () => Service.UpdateAsync(
            dto.Header.Id, new SaveStockCountRequest(null, null, "Late", null, dto.Header.UpdatedAt), "kim", None);
        await stale.Should().ThrowAsync<ConcurrencyException>();
        var missing = () => Service.UpdateAsync(-1, new SaveStockCountRequest(null, null, "x", null, dto.Header.UpdatedAt), "kim", None);
        await missing.Should().ThrowAsync<NotFoundException>();
    }

    [DatabaseFact, Trait("Id", "MM-UT-307"), Trait("Id", "MM-UT-601"), Trait("Rule", "MM-BR-307"), Trait("Rule", "MM-BR-601")]
    public async Task Delete_ReversesEveryDifferenceToday_AndAStaleDeleteIs409()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);
        await ReceiveAsync(m.LocItem, 3m, 4m);
        var dto = await Service.CreateAsync(
            Request(m, Day, new SaveStockCountLineRequest(m.Item, 8m), new SaveStockCountLineRequest(m.LocItem, 1m)), "kim", None);

        var stale = () => Service.DeleteAsync(dto.Header.Id, dto.Header.UpdatedAt.AddSeconds(-1), "kim", None);
        await stale.Should().ThrowAsync<ConcurrencyException>();
        await Service.DeleteAsync(dto.Header.Id, dto.Header.UpdatedAt, "kim", None);

        (await ReversalsAsync(dto.Header.CtNo)).Should().Equal(("CT", Today, -3m), ("CT", Today, 2m));
        (await OnHandAsync(m.Item), await OnHandAsync(m.LocItem)).Should().Be((5m, 3m));
        var gone = () => Service.GetAsync(dto.Header.Id, None);
        await gone.Should().ThrowAsync<NotFoundException>();
    }

    // The first line receives 4; the second takes 3 from a cable that has 1 left now, so the stock check fails after the header,
    // the lines and the first movement are written (MM-BR-001, MM-BR-603)
    [DatabaseFact, Trait("Id", "MM-UC-006-T03"), Trait("Id", "MM-UT-603"), Trait("Rule", "MM-BR-603")]
    public async Task AFailingLine_RollsTheWholeCountBack()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);
        await ReceiveAsync(m.LocItem, 5m, 10m);
        await IssueAsync(m.LocItem, 4m, Eighth);
        var before = await CountRowsAsync(m.Main);

        await ShouldFailAsync(
            Request(m, Fifth, new SaveStockCountLineRequest(m.Item, 9m), new SaveStockCountLineRequest(m.LocItem, 2m)), "MM-E-001");

        (await CountRowsAsync(m.Main)).Should().Be(before);
        (await OnHandAsync(m.Item), await OnHandAsync(m.LocItem)).Should().Be((5m, 1m));
        (await QueryAsync<int>("SELECT count(*)::int FROM mm_goods_movement WHERE item_id = @Id AND mov_type = 'CT'", new { Id = m.Item }))
            .Single().Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "MM-UC-006-T05"), Trait("Id", "MM-UT-305"), Trait("Id", "MM-UT-306"), Trait("Id", "MM-UT-358"),
     Trait("Id", "MM-UT-363"), Trait("Id", "MM-UT-713"), Trait("Id", "MM-UT-703"), Trait("Rule", "MM-BR-305"), Trait("Rule", "MM-BR-306"),
     Trait("Rule", "MM-BR-358"), Trait("Rule", "MM-BR-363"), Trait("Rule", "MM-BR-713"), Trait("Rule", "MM-BR-703")]
    public async Task WrongLines_AreRefused()
    {
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);

        await ShouldFailAsync(Request(m, Day, new SaveStockCountLineRequest(m.Item, -1m)), StockCountRules.NegativeQtyCode, 1, "I" + m.Key);
        await ShouldFailAsync(Request(m, Day, new SaveStockCountLineRequest(m.Service, 1m)), StockCountRules.ItemCode, 1, "S" + m.Key);
        await ShouldFailAsync(Request(m, Day, new SaveStockCountLineRequest(-5, 1m)), StockCountRules.ItemCode, 1, "-5");
        await ShouldFailAsync(
            Request(m, Day, new SaveStockCountLineRequest(m.Item, 1m), new SaveStockCountLineRequest(m.Item, 2m, LotNo: "*")),
            StockCountRules.DuplicateKeyCode, 2, "I" + m.Key);
        await ShouldFailAsync(
            Request(m, Day, new SaveStockCountLineRequest(m.Item, 1m, LocationId: m.Shelf)), StockKeyRules.LocationCode, "I" + m.Key,
            m.MainCode, "A1");
        await ShouldFailAsync(Request(m, Day, new SaveStockCountLineRequest(m.Item, 1m, LotNo: "B7")), StockKeyRules.LotCode, "I" + m.Key, "B7");
        await ShouldFailAsync(Request(m, Day, new SaveStockCountLineRequest(m.Item, 1m)) with { WarehouseId = null }, "Common-E-005", "warehouseId");
        await ShouldFailAsync(Request(m, Day, new SaveStockCountLineRequest(m.Item, 1m)) with { WarehouseId = m.Consignment }, "MM-E-710", m.ConsignmentCode);
        await ShouldFailAsync(Request(m, Day) with { Lines = [] }, "Common-E-005", "lines");
    }

    // MM-BR-358: the count names the Lot; a Lot the item does not have is MM-E-355. A Lot balance never goes below zero, even in
    // ALLOW_IN_MONTH: counting Lot A at 0 on the 5th takes 3, and the 2 issued from it on the 8th would leave −2 (MM-BR-356)
    [DatabaseFact, Trait("Id", "MM-UC-006-T06"), Trait("Id", "MM-UT-355"), Trait("Id", "MM-UT-356"), Trait("Id", "MM-UT-358"),
     Trait("Rule", "MM-BR-355"), Trait("Rule", "MM-BR-356"), Trait("Rule", "MM-BR-358")]
    public async Task LotItem_CountsEachLot_AnUnknownLotIsMmE355_AndALotBelowZeroIsMmE356InEitherMode()
    {
        await ModeAsync(AllowInMonth);
        var m = await MastersAsync();
        await ReceiveAsync(m.LotItem, 3m, 10m, lotNo: "A");
        await ReceiveAsync(m.LotItem, 4m, 10m, lotNo: "B");
        await PostAsync(new StockMovementRequest("GI", Eighth, m.LotItem, m.Main, -2m, RefKey: "GI-TEST", RefSeq: 1, LotNo: "A"));

        await ShouldFailAsync(Request(m, Fifth, new SaveStockCountLineRequest(m.LotItem, 1m, LotNo: "ZZ")), "MM-E-355", 1);
        await ShouldFailAsync(Request(m, Fifth, new SaveStockCountLineRequest(m.LotItem, 0m, LotNo: "A")), "MM-E-356");

        var dto = await Service.CreateAsync(
            Request(m, Fifth, new SaveStockCountLineRequest(m.LotItem, 2m, LotNo: "a"), new SaveStockCountLineRequest(m.LotItem, 5m, LotNo: "B"),
                new SaveStockCountLineRequest(m.LotItem, 1m)),
            "kim", None);

        dto.Lines.Select(l => (l.LotNo, l.OldQty, l.NewQty, l.DifQty)).Should().Equal(("A", 3m, 2m, -1m), ("B", 4m, 5m, 1m), ("*", 0m, 1m, 1m));
        (await LotOnHandAsync(m.LotItem)).Should().Equal(("*", 1m), ("A", 0m), ("B", 5m));

        // MM-BR-355: a count that decreases Lot '*' names it; without a Lot the line is refused with its line number
        await ShouldFailAsync(
            Request(m, Eighth, new SaveStockCountLineRequest(m.LotItem, 5m, LotNo: "B"), new SaveStockCountLineRequest(m.LotItem, 0m)),
            "MM-E-355", 2);
        var star = await Service.CreateAsync(Request(m, Eighth, new SaveStockCountLineRequest(m.LotItem, 0m, LotNo: "*")), "kim", None);
        star.Lines.Single().DifQty.Should().Be(-1m);
        (await LotOnHandAsync(m.LotItem)).Should().Equal(("*", 0m), ("A", 0m), ("B", 5m));
    }

    // Book 5 on the 4th; 4 issued on the 8th leave 1. Counting 2 on the 5th takes 3: the stock now would be −2 (MM-BR-001)
    [DatabaseFact, Trait("Id", "MM-UC-006-T07"), Trait("Id", "MM-UT-001"), Trait("Id", "MM-UT-602"), Trait("Rule", "MM-BR-001"),
     Trait("Rule", "MM-BR-602")]
    public async Task Deny_ADecreaseBelowTheStockNow_IsMmE001()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);
        await IssueAsync(m.Item, 4m, Eighth);

        await ShouldFailAsync(Request(m, Fifth, new SaveStockCountLineRequest(m.Item, 2m)), "MM-E-001");
        (await OnHandAsync(m.Item)).Should().Be(1m);
    }

    // As T07, but 10 more arrive on the 9th: the stock now stays 8, the 8th would read −2 (MM-BR-009)
    [DatabaseFact, Trait("Id", "MM-UC-006-T09"), Trait("Id", "MM-UT-009"), Trait("Rule", "MM-BR-009")]
    public async Task Deny_ADecreaseThatMakesALaterDayNegative_IsMmE009()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);
        await IssueAsync(m.Item, 4m, Eighth);
        await ReceiveAsync(m.Item, 10m, 10m, date: new DateOnly(2026, 11, 9));

        await ShouldFailAsync(Request(m, Fifth, new SaveStockCountLineRequest(m.Item, 2m)), "MM-E-009");
    }

    // The same count in ALLOW_IN_MONTH: −2 on the 8th is inside the month, which ends at 8, so it is saved (MM-BR-002)
    [DatabaseFact, Trait("Id", "MM-UC-006-T08"), Trait("Id", "MM-UT-002"), Trait("Rule", "MM-BR-002"), Trait("Rule", "MM-BR-010")]
    public async Task AllowInMonth_ANegativeDayInsideTheMonth_IsSaved()
    {
        await ModeAsync(AllowInMonth);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);
        await IssueAsync(m.Item, 4m, Eighth);
        await ReceiveAsync(m.Item, 10m, 10m, date: new DateOnly(2026, 11, 9));

        var dto = await Service.CreateAsync(Request(m, Fifth, new SaveStockCountLineRequest(m.Item, 2m)), "kim", None);

        (await MovementsAsync(dto.Header.CtNo)).Should().Equal(("CT", Fifth, -3m, -30m));
        (await OnHandAsync(m.Item)).Should().Be(8m);
    }

    // Without the receipt on the 9th, November ends at −2 (its last day with movements is the 8th, not the 30th): MM-BR-010
    [DatabaseFact, Trait("Id", "MM-UC-006-T10"), Trait("Id", "MM-UT-010"), Trait("Rule", "MM-BR-010")]
    public async Task AllowInMonth_ANegativeMonthEnd_IsMmE010()
    {
        await ModeAsync(AllowInMonth);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);
        await IssueAsync(m.Item, 4m, Eighth);

        await ShouldFailAsync(Request(m, Fifth, new SaveStockCountLineRequest(m.Item, 2m)), "MM-E-010");
    }

    // MM-BR-301: the countable items with the book of each Location and Lot that holds stock at the date, or '*' at 0
    [DatabaseFact, Trait("Id", "MM-UT-301"), Trait("Id", "MM-UT-358"), Trait("Rule", "MM-BR-301"), Trait("Rule", "MM-BR-358")]
    public async Task Sheet_ListsEachLocationAndLotWithStock_AnItemWithoutStockAtStar_AndNoServiceOrKit()
    {
        var m = await MastersAsync();
        await ReceiveAsync(m.LotItem, 3m, 10m, lotNo: "A");
        await ReceiveAsync(m.LotItem, 2m, 10m, lotNo: "B", date: Eighth);
        await PostAsync(new StockMovementRequest("GR", Day, m.LocItem, m.Main, 4m, 5m, "GR-TEST", 1, LocationId: m.Shelf));

        var sheet = await Service.GetSheetAsync(new StockCountSheetQuery { WarehouseId = m.Main, CtDt = Fifth, ValidFlag = "ALL" }, None);

        sheet.Should().BeEquivalentTo(new { WarehouseId = m.Main, WarehouseCode = m.MainCode, CtDt = Fifth }, o => o.ExcludingMissingMembers());
        sheet.Lines.Where(l => l.ItemCd.EndsWith(m.Key, StringComparison.Ordinal))
            .Select(l => (l.ItemCd, l.LocationCode, l.LotNo, l.OldQty, l.OldAmt)).Should().Equal(
                ("C" + m.Key, "A1", "*", 4m, 20m),
                ("I" + m.Key, "*", "*", 0m, 0m),
                ("L" + m.Key, "*", "A", 3m, 30m));
        var one = await Service.GetSheetAsync(new StockCountSheetQuery { WarehouseId = m.Main, ItemId = m.LotItem, ValidFlag = "ALL" }, None);
        one.CtDt.Should().Be(Today, "the count date defaults to today");
        one.Lines.Select(l => (l.LotNo, l.OldQty)).Should().Equal(("A", 3m), ("B", 2m));
        var noWarehouse = () => Service.GetSheetAsync(new StockCountSheetQuery(), None);
        (await noWarehouse.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-005");
    }

    [DatabaseFact, Trait("Id", "MM-UT-004"), Trait("Rule", "MM-BR-004")]
    public async Task ACountInAClosedMonth_IsMmE002()
    {
        var m = await MastersAsync();
        var added = (await QueryAsync<int>("SELECT count(*)::int FROM bc_company", new { })).Single() == 0;
        await ExecuteAsync("""
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            SELECT 'MAIN', 'Quro', 'US', 'USD', 'en', 'UTC', 't', 't' WHERE NOT EXISTS (SELECT 1 FROM bc_company);
            UPDATE bc_company SET close_year_month = '202611';
            """);
        try
        {
            await ShouldFailAsync(Request(m, new DateOnly(2026, 10, 31), new SaveStockCountLineRequest(m.Item, 1m)), "MM-E-002");
        }
        finally
        {
            await ExecuteAsync(added ? "DELETE FROM bc_company" : "UPDATE bc_company SET close_year_month = NULL");
        }
    }

    [DatabaseFact, Trait("Id", "CORE-084-T01")]
    public async Task Events_ACountAdjusts_ADeleteAdjustsBack_AndACountWithoutADifferenceWritesNone()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);
        var dto = await Service.CreateAsync(Request(m, Day, new SaveStockCountLineRequest(m.Item, 3m)), "kim", None);
        await Service.DeleteAsync(dto.Header.Id, dto.Header.UpdatedAt, "park", None);
        // the reversal is dated today, so the book is 5 again from today on
        var even = await Service.CreateAsync(Request(m, Today, new SaveStockCountLineRequest(m.Item, 5m)), "kim", None);

        var events = await db.OutboxAsync("CT", dto.Header.Id);

        events.Select(e => (e.EventType, e.EventDt, e.CreatedBy, e.MovementQty, e.MovementAmount)).Should().Equal(
            (PostingEventTypes.InventoryAdjusted, Day, "kim", -2m, -20m),
            (PostingEventTypes.InventoryAdjusted, Today, "park", 2m, 20m));
        events.Should().OnlyContain(e => e.DocNo == dto.Header.CtNo && e.CompanyId == db.Company.CompanyId);
        (await db.OutboxAsync("CT", even.Header.Id)).Should().BeEmpty();
    }

    private static SaveStockCountRequest Request(Masters m, DateOnly ctDt, params SaveStockCountLineRequest[] lines) =>
        new(ctDt, m.Main, "Count", lines);

    private async Task ShouldFailAsync(SaveStockCountRequest request, string code, params object[] args)
    {
        var save = () => Service.CreateAsync(request, "kim", None);
        var error = (await save.Should().ThrowAsync<DomainException>()).Which;
        error.Code.Should().Be(code);
        if (args.Length > 0)
        {
            error.Args.Should().Equal(args);
        }
    }

    private sealed record Masters(
        string Key, long Item, long LotItem, long LocItem, long Service, long Kit, long Main, string MainCode, long Second, long Consignment,
        string ConsignmentCode, long Shelf);

    private async Task<Masters> MastersAsync()
    {
        var key = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var ids = await connection.QuerySingleAsync<(long Item, long LotItem, long LocItem, long Service, long Kit, long Main, string MainCode, long Second, long Consignment, string ConsignmentCode)>(
            """
            WITH i AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('I' || @Key, 'Bolt', 'INVENTORY', 't', 't') RETURNING id),
                 l AS (INSERT INTO bc_item (item_cd, item_name, type, lot_managed, lot_managed_from, created_by, updated_by)
                       VALUES ('L' || @Key, 'Resin', 'INVENTORY', true, DATE '2026-10-01', 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_item (item_cd, item_name, type, location_managed, created_by, updated_by)
                       VALUES ('C' || @Key, 'Cable', 'INVENTORY', true, 't', 't') RETURNING id),
                 s AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('S' || @Key, 'Freight', 'SERVICE', 't', 't') RETURNING id),
                 k AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('K' || @Key, 'Kit', 'KIT', 't', 't') RETURNING id),
                 w AS (INSERT INTO bc_warehouse (warehouse_code, warehouse_name, business_place_id, created_by, updated_by)
                       VALUES ('W' || @Key, 'Second', (SELECT id FROM bc_business_place WHERE is_default), 't', 't') RETURNING id)
            SELECT (SELECT id FROM i), (SELECT id FROM l), (SELECT id FROM c), (SELECT id FROM s), (SELECT id FROM k),
                   (SELECT id FROM bc_warehouse WHERE is_default), (SELECT warehouse_code FROM bc_warehouse WHERE is_default),
                   (SELECT id FROM w),
                   (SELECT id FROM bc_warehouse WHERE warehouse_type = 'CONSIGNMENT'),
                   (SELECT warehouse_code FROM bc_warehouse WHERE warehouse_type = 'CONSIGNMENT')
            """,
            new { Key = key });
        await connection.ExecuteAsync(
            StarKeys.Ensure("@Main, @Second", "@Item, @LotItem, @LocItem, @Kit"), new { ids.Main, ids.Second, ids.Item, ids.LotItem, ids.LocItem, ids.Kit });
        var shelf = await connection.ExecuteScalarAsync<long>(
            """
            INSERT INTO bc_location (warehouse_id, location_code, created_by, updated_by)
            VALUES (@Main, 'A1', 't', 't') ON CONFLICT (warehouse_id, location_code) DO NOTHING;
            SELECT id FROM bc_location WHERE warehouse_id = @Main AND location_code = 'A1';
            """,
            new { ids.Main });
        return new Masters(
            key, ids.Item, ids.LotItem, ids.LocItem, ids.Service, ids.Kit, ids.Main, ids.MainCode, ids.Second, ids.Consignment, ids.ConsignmentCode,
            shelf);
    }

    // Receives stock in the default warehouse at this cost on Day (or the date given)
    private async Task ReceiveAsync(long item, decimal qty, decimal price, string? lotNo = null, DateOnly? date = null)
    {
        var main = (await QueryAsync<long>("SELECT id FROM bc_warehouse WHERE is_default", new { })).Single();
        await PostAsync(new StockMovementRequest("GR", date ?? Day, item, main, qty, price, "GR-TEST", 1, LotNo: lotNo));
    }

    private async Task IssueAsync(long item, decimal qty, DateOnly date)
    {
        var main = (await QueryAsync<long>("SELECT id FROM bc_warehouse WHERE is_default", new { })).Single();
        await PostAsync(new StockMovementRequest("GI", date, item, main, -qty, RefKey: "GI-TEST", RefSeq: 1));
    }

    private async Task PostAsync(StockMovementRequest request)
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        await Inventory.PostAsync([request], "kim", uow.Transaction, None);
        await uow.CommitAsync(None);
    }

    private async Task ModeAsync(string negativeStockMode) =>
        await ExecuteAsync($"UPDATE mm_inventory_setting SET negative_stock_mode = '{negativeStockMode}'");

    private async Task<decimal> OnHandAsync(long item) =>
        (await QueryAsync<decimal?>("SELECT sum(onhand_qty) FROM mm_onhand WHERE item_id = @Item", new { Item = item })).SingleOrDefault() ?? 0m;

    private async Task<List<(string LotNo, decimal Qty)>> LotOnHandAsync(long item) =>
        await QueryAsync<(string, decimal)>(
            """
            SELECT l.lot_no, sum(o.onhand_qty) FROM mm_onhand o JOIN mm_lot l ON l.id = o.lot_id
            WHERE o.item_id = @Item GROUP BY l.lot_no ORDER BY l.lot_no
            """,
            new { Item = item });

    private async Task<int> CountRowsAsync(long warehouse) =>
        (await QueryAsync<int>("SELECT count(*)::int FROM mm_stock_count WHERE warehouse_id = @Id", new { Id = warehouse })).Single();

    // Original movements of a count in id order: type, date, qty and amount
    private async Task<List<(string MovType, DateOnly DocumentDt, decimal Qty, decimal Amount)>> MovementsAsync(string no) =>
        await QueryAsync<(string, DateOnly, decimal, decimal)>(
            "SELECT mov_type, document_dt, qty, amount FROM mm_goods_movement WHERE ref_key = @No AND parent_movement_id IS NULL ORDER BY id",
            new { No = no });

    private async Task<List<(string MovType, DateOnly DocumentDt, decimal Qty)>> ReversalsAsync(string no) =>
        await QueryAsync<(string, DateOnly, decimal)>(
            "SELECT mov_type, document_dt, qty FROM mm_goods_movement WHERE ref_key = @No AND parent_movement_id IS NOT NULL ORDER BY id",
            new { No = no });

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(sql);
    }

    private async Task<List<T>> QueryAsync<T>(string sql, object parameters)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return [.. await connection.QueryAsync<T>(sql, parameters)];
    }

    private sealed class AnyCode : ICodeValidator
    {
        public Task EnsureValidAsync(string majorCode, string? value, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FixedClock : IBusinessClock
    {
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => StockCountServiceTests.Today;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }
}
