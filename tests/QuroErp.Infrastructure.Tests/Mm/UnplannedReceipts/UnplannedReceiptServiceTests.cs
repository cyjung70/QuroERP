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
using QuroErp.Application.Mm.UnplannedReceipts;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.UnplannedReceipts;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.UnplannedReceipts;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.UnplannedReceipts;

/// <summary>Own schema for the unplanned receipt tests: the service commits, so its rows must not reach other test classes.</summary>
[CollectionDefinition(Name)]
public sealed class UnplannedReceiptSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "UnplannedReceiptSchema";
}

/// <summary>
/// Unplanned receipts on real PostgreSQL (MM-UC-005, TASK-MM-009). Without a company the base currency is USD (2 decimals). Each test
/// makes its own items: a plain one, a Lot-managed one, a Location-managed one, a Service, a Kit of the plain item and a second
/// warehouse; it sets the negative stock mode it needs. Receipts default to <see cref="Day"/>; today is <see cref="Today"/>.
/// </summary>
[Collection(UnplannedReceiptSchemaDefinition.Name)]
public partial class UnplannedReceiptServiceTests(AuthSchemaFixture db)
{
    private const string Deny = "DENY";
    private const string AllowInMonth = "ALLOW_IN_MONTH";
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 11, 4);
    private static readonly DateOnly Today = new(2026, 11, 10);

    private UnplannedReceiptService Service => new(
        db.Get<IUnplannedReceiptRepository>(), db.Get<IInventoryRepository>(), db.Get<IWarehouseRepository>(), db.Get<ILocalizationRepository>(),
        new CodeValidator(db.Get<ICodeRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company), Inventory,
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), new FixedClock(), db.Get<IUnitOfWorkFactory>(), db.Company,
        db.Publisher());

    private InventoryService Inventory => new(
        db.Get<IInventoryRepository>(), db.Get<IInventorySettingRepository>(), db.Get<ISetComponentRepository>(),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), db.Get<ICompanyReferenceRepository>(), db.Company);

    // Cost: 4 for 10, 1 free and 2 for 6 make 7 for 16, so the moving average is 16 / 7 (MM-BR-005, item level)
    [DatabaseFact, Trait("Id", "MM-UC-005-T01"), Trait("Id", "MM-UT-204"), Trait("Id", "MM-UT-208"), Trait("Id", "MM-UT-203"),
     Trait("Id", "MM-UT-703"), Trait("Rule", "MM-BR-204"), Trait("Rule", "MM-BR-208"), Trait("Rule", "MM-BR-203"), Trait("Rule", "MM-BR-703"),
     Trait("Rule", "MM-BR-005")]
    public async Task Create_NumbersTheReceipt_AndReceivesEveryLine_IntoItsWarehouse_AtItsAmount()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();

        var dto = await Service.CreateAsync(
            Request(m, Line(m.Item, 4m, 10m), Line(m.Item, 1m, 0m), Line(m.Item, 2m, 6m) with { WarehouseId = m.Second }), "kim", None);

        dto.UrNo.Should().MatchRegex(@"^UR2611\d{6}$");
        dto.Should().BeEquivalentTo(new
        {
            UrDt = Day,
            Dept = "SALES",
            Requestor = "LEE",
            Remarks = "Initial stock",
            WarehouseId = m.Main,
            TotAmt = 16m,
            CreatedBy = "kim",
        });
        dto.Lines.Select(l => (l.Seq, l.ItemId, l.WarehouseId, l.LocationCode, l.LotNo, l.UrQty, l.UrAmt)).Should().Equal(
            (1, m.Item, m.Main, "*", "*", 4m, 10m), (2, m.Item, m.Main, "*", "*", 1m, 0m), (3, m.Item, m.Second, "*", "*", 2m, 6m));
        dto.Lines.Select(l => l.OnHandQty).Should().Equal(5m, 5m, 2m);
        (await MovementsAsync(dto.UrNo)).Should().Equal(
            ("UR", m.Main, 4m, 10m, false), ("UR", m.Main, 1m, 0m, false), ("UR", m.Second, 2m, 6m, false));
        (await OnHandAsync(m.Item, m.Main), await OnHandAsync(m.Item, m.Second)).Should().Be((5m, 2m));
        (await ItemValueAsync(m.Item)).Should().Be((7m, 16m, 16m / 7m));
        (await Service.GetAsync(dto.Id, None)).Should().BeEquivalentTo(dto);

        var second = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 1m)), "kim", None);
        second.UrNo.Should().Be(Next(dto.UrNo), "the number counts up inside the month");
    }

    [DatabaseFact, Trait("Id", "MM-UC-005-T02"), Trait("Id", "MM-UT-206"), Trait("Id", "MM-UT-601"), Trait("Rule", "MM-BR-206"),
     Trait("Rule", "MM-BR-204"), Trait("Rule", "MM-BR-601")]
    public async Task Update_KeepsSavedLines_AddsNewOnes_AndTakesBackTheDeletedOnes_OnTheReceiptDate()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        var dto = await Service.CreateAsync(Request(m, Line(m.Item, 4m, 8m), Line(m.Item, 2m, 6m)), "kim", None);

        var updated = await Service.UpdateAsync(
            dto.Id,
            Request(m, Kept(dto.Lines[0]), Line(m.Item, 3m, 3m)) with { Remarks = "Fixed", Requestor = "park", UpdatedAt = dto.UpdatedAt },
            "lee", None);

        updated.UrNo.Should().Be(dto.UrNo);
        (updated.Remarks, updated.Requestor, updated.UpdatedBy).Should().Be(("Fixed", "PARK", "lee"));
        updated.Lines.Select(l => (l.Seq, l.UrQty, l.UrAmt)).Should().Equal((1, 4m, 8m), (3, 3m, 3m));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(7m);
        (await ReversalsAsync(dto.UrNo)).Should().Equal(("UR", m.Main, -2m, Day));

        // MM-BR-206: a saved line comes back as it was
        var changed = () => Service.UpdateAsync(
            dto.Id, Request(m, Kept(updated.Lines[0]) with { UrQty = 5m }) with { UpdatedAt = updated.UpdatedAt }, "lee", None);
        var error = (await changed.Should().ThrowAsync<DomainException>()).Which;
        (error.Code, error.Args).Should().BeEquivalentTo((UnplannedReceiptRules.LineChangedCode, new object[] { 1 }));

        // A header-only change moves no stock
        var header = await Service.UpdateAsync(
            dto.Id, Request(m, [.. updated.Lines.Select(Kept)]) with { Dept = "PURCHASE", UpdatedAt = updated.UpdatedAt }, "lee", None);
        header.Dept.Should().Be("PURCHASE");
        (await MovementsAsync(dto.UrNo)).Should().HaveCount(3);
    }

    [DatabaseFact, Trait("Id", "MM-UT-205"), Trait("Rule", "MM-BR-205")]
    public async Task Update_TheDateOfAReceiptWithLines_IsMmE205_AndWithoutLinesItChanges()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        var dto = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 1m)), "kim", None);

        var move = () => Service.UpdateAsync(
            dto.Id, Request(m, Kept(dto.Lines[0])) with { UrDt = Day.AddDays(1), UpdatedAt = dto.UpdatedAt }, "kim", None);
        var error = (await move.Should().ThrowAsync<DomainException>()).Which;
        (error.Code, error.Args).Should().BeEquivalentTo((UnplannedReceiptRules.DateChangedCode, new object[] { dto.UrNo }));

        var empty = await Service.CreateAsync(Request(m), "kim", None);
        var moved = await Service.UpdateAsync(empty.Id, Request(m) with { UrDt = Day.AddDays(1), UpdatedAt = empty.UpdatedAt }, "kim", None);
        moved.UrDt.Should().Be(Day.AddDays(1));
    }

    [DatabaseFact, Trait("Id", "MM-UC-005-T03"), Trait("Id", "MM-UT-202"), Trait("Id", "MM-UT-201"), Trait("Rule", "MM-BR-202"),
     Trait("Rule", "MM-BR-201"), Trait("Rule", "MM-BR-008")]
    public async Task AWrongLine_RollsTheWholeSaveBack()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        var receipts = await CountAsync("SELECT count(*) FROM mm_unplanned_receipt WHERE @Id = @Id", 0);

        await ShouldFailAsync(Request(m, Line(m.Item, 1m, 1m), Line(m.Service, 1m, 1m)), UnplannedReceiptRules.ItemCode, 2, "S" + m.Key);
        await ShouldFailAsync(Request(m, Line(m.Item, 1m, 1m), Line(m.Item, 0m, 1m)), UnplannedReceiptRules.QtyCode, 2);
        await ShouldFailAsync(Request(m, Line(m.Item, 1m, -1m)), UnplannedReceiptRules.AmountCode, 1);
        // MM-E-713 comes from the stock posting, after the header and the number are written
        await ShouldFailAsync(Request(m, Line(m.Item, 1m, 1m), Line(m.Item, 1m, 1m) with { LocationId = m.Shelf }), "MM-E-713");

        (await CountAsync("SELECT count(*) FROM mm_unplanned_receipt WHERE @Id = @Id", 0)).Should().Be(receipts);
        (await OnHandAsync(m.Item, m.Main)).Should().Be(0m);
    }

    [DatabaseFact, Trait("Id", "MM-UC-005-T04")]
    public async Task AStaleUpdateOrDelete_Is409()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        var dto = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 1m)), "kim", None);

        var update = () => Service.UpdateAsync(
            dto.Id, Request(m, Kept(dto.Lines[0])) with { UpdatedAt = dto.UpdatedAt.AddSeconds(-1) }, "kim", None);
        var delete = () => Service.DeleteAsync(dto.Id, dto.UpdatedAt.AddSeconds(-1), "kim", None);
        var otherLine = () => Service.UpdateAsync(
            dto.Id, Request(m, Kept(dto.Lines[0]) with { Id = dto.Lines[0].Id + 100000 }) with { UpdatedAt = dto.UpdatedAt }, "kim", None);

        await update.Should().ThrowAsync<ConcurrencyException>();
        await delete.Should().ThrowAsync<ConcurrencyException>();
        await otherLine.Should().ThrowAsync<ConcurrencyException>();
        var missing = () => Service.GetAsync(-1, None);
        await missing.Should().ThrowAsync<NotFoundException>();
    }

    [DatabaseFact, Trait("Id", "MM-UT-207"), Trait("Rule", "MM-BR-207"), Trait("Rule", "MM-BR-601")]
    public async Task Delete_TakesBackEveryLine_OnToday_AndDeletesTheReceipt()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        var dto = await Service.CreateAsync(Request(m, Line(m.Item, 4m, 8m), Line(m.Item, 2m, 6m) with { WarehouseId = m.Second }), "kim", None);

        await Service.DeleteAsync(dto.Id, dto.UpdatedAt, "kim", None);

        (await ReversalsAsync(dto.UrNo)).Should().Equal(("UR", m.Main, -4m, Today), ("UR", m.Second, -2m, Today));
        (await OnHandAsync(m.Item, m.Main), await OnHandAsync(m.Item, m.Second)).Should().Be((0m, 0m));
        (await CountAsync("SELECT count(*) FROM mm_unplanned_receipt WHERE id = @Id", dto.Id)).Should().Be(0);
        var gone = () => Service.GetAsync(dto.Id, None);
        await gone.Should().ThrowAsync<NotFoundException>();
    }

    [DatabaseFact, Trait("Id", "MM-UT-007"), Trait("Rule", "MM-BR-007"), Trait("Rule", "MM-BR-202")]
    public async Task AKitLine_ReceivesItsComponents_AndKeepsTheStarKeys()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();

        var dto = await Service.CreateAsync(Request(m, Line(m.Kit, 2m, 0m)), "kim", None);

        dto.Lines.Single().Should().BeEquivalentTo(new { ItemId = m.Kit, LocationCode = "*", LotNo = "*", UrQty = 2m });
        (await OnHandAsync(m.Item, m.Main)).Should().Be(6m, "the Kit holds 3 of the plain item");
        await Service.DeleteAsync(dto.Id, dto.UpdatedAt, "kim", None);
        (await OnHandAsync(m.Item, m.Main)).Should().Be(0m);
    }

    [DatabaseFact, Trait("Id", "MM-UT-713"), Trait("Id", "MM-UT-710"), Trait("Rule", "MM-BR-713"), Trait("Rule", "MM-BR-710")]
    public async Task ALocationManagedItem_GoesToTheLocationAsked_AndTheConsignmentWarehouseIsRefused()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();

        var dto = await Service.CreateAsync(Request(m, Line(m.LocItem, 2m, 2m) with { LocationId = m.Shelf }), "kim", None);

        dto.Lines.Single().LocationCode.Should().Be("A1");
        (await LocationOnHandAsync(m.LocItem, m.Main)).Should().Equal(("A1", 2m));
        await ShouldFailAsync(Request(m, Line(m.Item, 1m, 1m) with { WarehouseId = m.Consignment }), "MM-E-710", m.ConsignmentCode);
        await ShouldFailAsync(Request(m, Line(m.Item, 1m, 1m)) with { Dept = "NOPE" }, "Common-E-002");
        await ShouldFailAsync(Request(m, Line(m.Item, 1m, 1m)) with { Requestor = " " }, "Common-E-005", "requestor");
    }

    // MM-BR-365: a receipt that is not a purchase receipt goes to Lot '*', or to a Lot the item already has
    [DatabaseFact, Trait("Id", "MM-UC-005-T06"), Trait("Id", "MM-UT-365"), Trait("Id", "MM-UT-363"), Trait("Id", "MM-UT-353"),
     Trait("Id", "MM-UT-354"), Trait("Rule", "MM-BR-365"), Trait("Rule", "MM-BR-363"), Trait("Rule", "MM-BR-353"), Trait("Rule", "MM-BR-354")]
    public async Task ALotManagedItem_TakesLotStar_OrALotItHas_AndNeverMakesALot()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.LotItem, 1m, 10m, "A1");
        var a1 = (await QueryAsync<long>("SELECT id FROM mm_lot WHERE item_id = @Item AND lot_no = 'A1'", new { Item = m.LotItem })).Single();

        var dto = await Service.CreateAsync(
            Request(m, Line(m.LotItem, 2m, 2m), Line(m.LotItem, 3m, 3m) with { LotNo = "a1" }, Line(m.LotItem, 1m, 1m) with { LotId = a1 }),
            "kim", None);

        dto.Lines.Select(l => l.LotNo).Should().Equal("*", "A1", "A1");
        (await LotOnHandAsync(m.LotItem, m.Main)).Should().Equal(("*", 2m), ("A1", 5m));
        await ShouldFailAsync(Request(m, Line(m.LotItem, 1m, 1m) with { LotNo = "NEW" }), "MM-E-352");
        await ShouldFailAsync(Request(m, Line(m.Item, 1m, 1m) with { LotNo = "A1" }), "MM-E-363");
        (await QueryAsync<int>("SELECT count(*)::int FROM mm_lot WHERE item_id = @Item", new { Item = m.LotItem })).Single()
            .Should().Be(2, "only Lot '*' and A1");
    }

    [DatabaseFact, Trait("Id", "MM-UC-005-T06"), Trait("Id", "MM-UT-356"), Trait("Id", "MM-UT-355"), Trait("Rule", "MM-BR-356"),
     Trait("Rule", "MM-BR-355")]
    public async Task TakingBackALotReceiptThatWasUsed_IsMmE356_EvenInAllowInMonth()
    {
        await ModeAsync(AllowInMonth);
        var m = await MastersAsync();
        await ReceiveAsync(m.LotItem, 1m, 10m, "A1");
        var dto = await Service.CreateAsync(Request(m, Line(m.LotItem, 3m, 3m) with { LotNo = "A1" }), "kim", None);
        // Lot A1 issues 2 of the 4 it holds; Lot '*' keeps the item + warehouse above 0, so only the Lot balance stops the delete
        await PostAsync(new StockMovementRequest("GI", Day, m.LotItem, m.Main, -2m, RefKey: "GI-TEST", RefSeq: 1, LotNo: "A1"));
        await PostAsync(new StockMovementRequest("UR", Day, m.LotItem, m.Main, 10m, 1m, "UR-TEST", 1));

        var delete = () => Service.DeleteAsync(dto.Id, dto.UpdatedAt, "kim", None);
        (await delete.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-356");
        var edit = () => Service.UpdateAsync(dto.Id, Request(m) with { UpdatedAt = dto.UpdatedAt }, "kim", None);
        (await edit.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-356");
        (await LotOnHandAsync(m.LotItem, m.Main)).Should().Equal(("*", 10m), ("A1", 2m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-005-T07"), Trait("Id", "MM-UT-001"), Trait("Rule", "MM-BR-001"), Trait("Rule", "MM-BR-602")]
    public async Task Deny_TakingBackMoreThanTheWarehouseHolds_IsMmE001()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        var dto = await Service.CreateAsync(Request(m, Line(m.Item, 5m, 5m)), "kim", None);
        await IssueAsync(m.Item, m.Main, 4m);

        var delete = () => Service.DeleteAsync(dto.Id, dto.UpdatedAt, "kim", None);

        (await delete.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-001");
        (await OnHandAsync(m.Item, m.Main)).Should().Be(1m);
    }

    [DatabaseFact, Trait("Id", "MM-UC-005-T08"), Trait("Id", "MM-UT-002"), Trait("Rule", "MM-BR-002"), Trait("Rule", "MM-BR-003")]
    public async Task AllowInMonth_ANegativeBalanceInTheMonth_IsSaved_AndMarked()
    {
        await ModeAsync(AllowInMonth);
        var m = await MastersAsync();
        var dto = await Service.CreateAsync(Request(m, Line(m.Item, 5m, 5m)), "kim", None);
        await IssueAsync(m.Item, m.Main, 4m);
        // A receipt later in the month keeps the month end above 0
        await PostAsync(new StockMovementRequest("UR", new DateOnly(2026, 11, 20), m.Item, m.Main, 5m, 1m, "UR-TEST", 1));

        await Service.DeleteAsync(dto.Id, dto.UpdatedAt, "kim", None);

        (await QueryAsync<bool>(
            "SELECT negative_stock FROM mm_goods_movement WHERE ref_key = @No AND parent_movement_id IS NOT NULL", new { No = dto.UrNo }))
            .Should().Equal(true);
    }

    // MM-BR-601: an edit takes the deleted line back on the 4th; stock now is 6, so only the balance of the 6th (3 − 3 − 2) stops it
    [DatabaseFact, Trait("Id", "MM-UC-005-T09"), Trait("Id", "MM-UT-009"), Trait("Rule", "MM-BR-009"), Trait("Rule", "MM-BR-601")]
    public async Task Deny_AnEditThatMakesALaterBalanceNegative_IsMmE009()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        var dto = await Service.CreateAsync(Request(m, Line(m.Item, 3m, 3m)), "kim", None);
        await IssueAsync(m.Item, m.Main, 2m, new DateOnly(2026, 11, 6));
        await PostAsync(new StockMovementRequest("UR", new DateOnly(2026, 11, 20), m.Item, m.Main, 5m, 1m, "UR-TEST", 1));

        var edit = () => Service.UpdateAsync(dto.Id, Request(m) with { UpdatedAt = dto.UpdatedAt }, "kim", None);

        (await edit.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-009");
    }

    // October has no deal on its last day: the month-end balance is the one after the 25th
    [DatabaseFact, Trait("Id", "MM-UC-005-T10"), Trait("Id", "MM-UT-010"), Trait("Rule", "MM-BR-010")]
    public async Task AllowInMonth_AnEditThatMakesAMonthEndNegative_IsMmE010()
    {
        await ModeAsync(AllowInMonth);
        var m = await MastersAsync();
        var october = new DateOnly(2026, 10, 20);
        var dto = await Service.CreateAsync(Request(m, Line(m.Item, 3m, 3m)) with { UrDt = october }, "kim", None);
        await IssueAsync(m.Item, m.Main, 3m, new DateOnly(2026, 10, 25));
        await PostAsync(new StockMovementRequest("UR", new DateOnly(2026, 11, 2), m.Item, m.Main, 5m, 1m, "UR-TEST", 1));

        var edit = () => Service.UpdateAsync(dto.Id, Request(m) with { UrDt = october, UpdatedAt = dto.UpdatedAt }, "kim", None);

        (await edit.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-010");
    }

    [DatabaseFact, Trait("Id", "MM-UT-004"), Trait("Rule", "MM-BR-004")]
    public async Task AReceiptOfAClosedMonth_CannotBeChangedOrDeleted_MmE002()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        var dto = await Service.CreateAsync(Request(m, Line(m.Item, 2m, 2m)) with { UrDt = new DateOnly(2026, 10, 20) }, "kim", None);
        // close_year_month is the first open month, so 202611 closes October. The test schema has no company row until one is set
        // up; this class owns its schema, so the row goes again afterwards
        var added = (await QueryAsync<int>("SELECT count(*)::int FROM bc_company", new { })).Single() == 0;
        await using (var connection = new NpgsqlConnection(db.ConnectionString))
        {
            await connection.ExecuteAsync("""
                INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
                SELECT 'MAIN', 'Quro', 'US', 'USD', 'en', 'UTC', 't', 't' WHERE NOT EXISTS (SELECT 1 FROM bc_company);
                UPDATE bc_company SET close_year_month = '202611';
                """);
        }
        try
        {
            var change = () => Service.UpdateAsync(
                dto.Id, Request(m, Kept(dto.Lines[0])) with { UrDt = dto.UrDt, Remarks = "Late", UpdatedAt = dto.UpdatedAt }, "kim", None);
            (await change.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-002");
            var delete = () => Service.DeleteAsync(dto.Id, dto.UpdatedAt, "kim", None);
            (await delete.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-002");
        }
        finally
        {
            await using var connection = new NpgsqlConnection(db.ConnectionString);
            await connection.ExecuteAsync(added ? "DELETE FROM bc_company" : "UPDATE bc_company SET close_year_month = NULL");
        }
        (await OnHandAsync(m.Item, m.Main)).Should().Be(2m);
    }

    [DatabaseFact, Trait("Id", "MM-UT-209"), Trait("Id", "MM-UT-210"), Trait("Id", "MM-UT-211"), Trait("Rule", "MM-BR-209"),
     Trait("Rule", "MM-BR-210"), Trait("Rule", "MM-BR-211")]
    public async Task LineFile_GivesLinesWithTheHeaderWarehouse_OrOnlyTheErrorRows_AndSavesNothing()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ExecuteAsync("UPDATE bc_item SET valid_flag = 'N' WHERE id = @Id", m.LocItem);
        var receipts = await CountAsync("SELECT count(*) FROM mm_unplanned_receipt WHERE @Id = @Id", 0);

        var good = await Service.ReadLineFileAsync(
            new UnplannedReceiptLineFileQuery { WarehouseId = m.Second }, $"i{m.Key},2,5\n\nL{m.Key},1,0", 20, None);
        var bad = await Service.ReadLineFileAsync(
            new UnplannedReceiptLineFileQuery { WarehouseId = m.Second },
            $"I{m.Key},2,5\nX{m.Key},1,1\nC{m.Key},1,1\nS{m.Key},1,1\nI{m.Key},1", 60, None);

        good.Errors.Should().BeEmpty();
        good.Lines.Select(l => (l.LineNo, l.ItemId, l.UrQty, l.UrAmt, l.WarehouseId)).Should().Equal(
            (1, m.Item, 2m, 5m, (long?)m.Second), (3, m.LotItem, 1m, 0m, (long?)m.Second));
        bad.Lines.Should().BeEmpty();
        bad.Errors.Select(e => (e.LineNo, e.Reason)).Should().Equal(
            (2, "NOT_FOUND"), (3, "NOT_IN_USE"), (4, "NOT_STOCK"), (5, "FORMAT"));
        (await CountAsync("SELECT count(*) FROM mm_unplanned_receipt WHERE @Id = @Id", 0)).Should().Be(receipts);
    }

    [DatabaseFact]
    public async Task Search_FindsByNumberStartWarehouseDeptAndDate()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        var dto = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 1m)) with { WarehouseId = m.Second }, "kim", None);

        var found = await Service.SearchAsync(
            new UnplannedReceiptSearchQuery { UrNo = dto.UrNo.ToLowerInvariant(), WarehouseId = m.Second, Dept = "SALES", From = Day, To = Day }, None);

        found.Should().ContainSingle().Which.Should().BeEquivalentTo(new { dto.Id, LineCount = 1, TotAmt = 1m, WarehouseCode = "W" + m.Key });
        (await Service.SearchAsync(new UnplannedReceiptSearchQuery { WarehouseId = m.Second, Dept = "PURCHASE" }, None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "CORE-084-T01")]
    public async Task Events_CreatePosts_AnEditReversesThenPosts_ADeleteReverses()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        var dto = await Service.CreateAsync(Request(m, Line(m.Item, 2m, 4m)), "kim", None);
        var updated = await Service.UpdateAsync(dto.Id, Request(m, Line(m.Item, 1m, 3m)) with { UpdatedAt = dto.UpdatedAt }, "lee", None);
        var header = await Service.UpdateAsync(
            dto.Id, Request(m, Kept(updated.Lines[0])) with { Remarks = "No stock moves", UpdatedAt = updated.UpdatedAt }, "lee", None);
        await Service.DeleteAsync(dto.Id, header.UpdatedAt, "park", None);

        var events = await db.OutboxAsync("UR", dto.Id);

        events.Select(e => (e.EventType, e.EventDt, e.CreatedBy, e.MovementAmount)).Should().Equal(
            (PostingEventTypes.GoodsReceiptPosted, Day, "kim", 4m),
            (PostingEventTypes.GoodsReceiptReversed, Day, "lee", -4m),
            (PostingEventTypes.GoodsReceiptPosted, Day, "lee", 3m),
            (PostingEventTypes.GoodsReceiptReversed, Today, "park", -3m));
        events.Should().OnlyContain(e => e.DocNo == dto.UrNo && e.CompanyId == db.Company.CompanyId);
    }

    private static SaveUnplannedReceiptLineRequest Line(long item, decimal qty, decimal amount) => new(null, item, qty, amount);

    private static SaveUnplannedReceiptLineRequest Kept(UnplannedReceiptLineDto line) =>
        new(line.Id, line.ItemId, line.UrQty, line.UrAmt, line.WarehouseId, line.LocationId, line.LotId);

    private static SaveUnplannedReceiptRequest Request(Masters m, params SaveUnplannedReceiptLineRequest[] lines) =>
        new(Day, "SALES", " lee ", " Initial stock ", m.Main, lines);

    private static string Next(string urNo) => urNo[..6] + (int.Parse(urNo[6..], System.Globalization.CultureInfo.InvariantCulture) + 1).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    private async Task ShouldFailAsync(SaveUnplannedReceiptRequest request, string code, params object[] args)
    {
        var act = () => Service.CreateAsync(request, "kim", None);
        var error = (await act.Should().ThrowAsync<DomainException>()).Which;
        error.Code.Should().Be(code);
        if (args.Length > 0)
        {
            error.Args.Should().BeEquivalentTo(args, o => o.WithStrictOrdering());
        }
    }

    private sealed record Masters(
        string Key, long Item, long LotItem, long LocItem, long Service, long Kit, long Main, long Second, long Consignment,
        string ConsignmentCode, long Shelf);

    private async Task<Masters> MastersAsync()
    {
        var key = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var ids = await connection.QuerySingleAsync<(long Item, long LotItem, long LocItem, long Service, long Kit, long Main, long Second, long Consignment, string ConsignmentCode)>(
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
                       VALUES ('K' || @Key, 'Bolt kit', 'KIT', 't', 't') RETURNING id),
                 w AS (INSERT INTO bc_warehouse (warehouse_code, warehouse_name, business_place_id, created_by, updated_by)
                       VALUES ('W' || @Key, 'Second', (SELECT id FROM bc_business_place WHERE is_default), 't', 't') RETURNING id)
            SELECT (SELECT id FROM i), (SELECT id FROM l), (SELECT id FROM c), (SELECT id FROM s), (SELECT id FROM k),
                   (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM w),
                   (SELECT id FROM bc_warehouse WHERE warehouse_type = 'CONSIGNMENT'),
                   (SELECT warehouse_code FROM bc_warehouse WHERE warehouse_type = 'CONSIGNMENT')
            """,
            new { Key = key });
        await connection.ExecuteAsync(
            StarKeys.Ensure("@Main, @Second", "@Item, @LotItem, @LocItem, @Kit") + """

            INSERT INTO sd_bom (parent_item_id, seq, child_item_id, child_qty, created_by, updated_by) VALUES (@Kit, 1, @Item, 3, 't', 't');
            """,
            new { ids.Main, ids.Second, ids.Item, ids.LotItem, ids.LocItem, ids.Kit });
        var shelf = await connection.ExecuteScalarAsync<long>(
            """
            INSERT INTO bc_location (warehouse_id, location_code, created_by, updated_by)
            VALUES (@Main, 'A1', 't', 't') ON CONFLICT (warehouse_id, location_code) DO NOTHING;
            SELECT id FROM bc_location WHERE warehouse_id = @Main AND location_code = 'A1';
            """,
            new { ids.Main });
        return new Masters(
            key, ids.Item, ids.LotItem, ids.LocItem, ids.Service, ids.Kit, ids.Main, ids.Second, ids.Consignment, ids.ConsignmentCode, shelf);
    }

    // A purchase receipt in the default warehouse at this cost on Day; it makes the Lot it names
    private async Task ReceiveAsync(long item, decimal qty, decimal price, string? lotNo = null)
    {
        var main = (await QueryAsync<long>("SELECT id FROM bc_warehouse WHERE is_default", new { })).Single();
        await PostAsync(new StockMovementRequest("GR", Day, item, main, qty, price, "GR-TEST", 1, LotNo: lotNo));
    }

    private Task IssueAsync(long item, long warehouse, decimal qty, DateOnly? date = null) =>
        PostAsync(new StockMovementRequest("GI", date ?? Day, item, warehouse, -qty, RefKey: "GI-TEST", RefSeq: 1));

    private async Task PostAsync(StockMovementRequest request)
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        await Inventory.PostAsync([request], "kim", uow.Transaction, None);
        await uow.CommitAsync(None);
    }

    private async Task ModeAsync(string negativeStockMode)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync("UPDATE mm_inventory_setting SET negative_stock_mode = @Mode", new { Mode = negativeStockMode });
    }

    private async Task<decimal> OnHandAsync(long item, long warehouse) =>
        (await QueryAsync<decimal?>(
            "SELECT sum(onhand_qty) FROM mm_onhand WHERE item_id = @Item AND warehouse_id = @Warehouse", new { Item = item, Warehouse = warehouse }))
        .SingleOrDefault() ?? 0m;

    private async Task<List<(string LotNo, decimal Qty)>> LotOnHandAsync(long item, long warehouse) =>
        await QueryAsync<(string, decimal)>(
            """
            SELECT l.lot_no, sum(o.onhand_qty) FROM mm_onhand o JOIN mm_lot l ON l.id = o.lot_id
            WHERE o.item_id = @Item AND o.warehouse_id = @Warehouse AND o.onhand_qty <> 0
            GROUP BY l.lot_no ORDER BY l.lot_no
            """,
            new { Item = item, Warehouse = warehouse });

    private async Task<List<(string LocationCode, decimal Qty)>> LocationOnHandAsync(long item, long warehouse) =>
        await QueryAsync<(string, decimal)>(
            """
            SELECT c.location_code, sum(o.onhand_qty) FROM mm_onhand o JOIN bc_location c ON c.id = o.location_id
            WHERE o.item_id = @Item AND o.warehouse_id = @Warehouse AND o.onhand_qty <> 0
            GROUP BY c.location_code ORDER BY c.location_code
            """,
            new { Item = item, Warehouse = warehouse });

    private async Task<(decimal OnHand, decimal Value, decimal Cost)> ItemValueAsync(long item) =>
        (await QueryAsync<(decimal, decimal, decimal)>(
            "SELECT coalesce(onhand_qty, 0), coalesce(stk_val, 0), coalesce(mvg_cost, 0) FROM bc_item WHERE id = @Item", new { Item = item }))
        .Single();

    // Original movements of a document in id order: type, warehouse, qty, amount and the negative stock mark
    private async Task<List<(string MovType, long WarehouseId, decimal Qty, decimal Amount, bool NegativeStock)>> MovementsAsync(string no) =>
        await QueryAsync<(string, long, decimal, decimal, bool)>(
            """
            SELECT mov_type, warehouse_id, qty, amount, negative_stock FROM mm_goods_movement
            WHERE ref_key = @No AND parent_movement_id IS NULL ORDER BY id
            """,
            new { No = no });

    private async Task<List<(string MovType, long WarehouseId, decimal Qty, DateOnly DocumentDt)>> ReversalsAsync(string no) =>
        await QueryAsync<(string, long, decimal, DateOnly)>(
            "SELECT mov_type, warehouse_id, qty, document_dt FROM mm_goods_movement WHERE ref_key = @No AND parent_movement_id IS NOT NULL ORDER BY id",
            new { No = no });

    private async Task<int> CountAsync(string sql, long id) => (await QueryAsync<int>(sql, new { Id = id })).Single();

    private async Task ExecuteAsync(string sql, long id)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(sql, new { Id = id });
    }

    private async Task<List<T>> QueryAsync<T>(string sql, object parameters)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return [.. await connection.QueryAsync<T>(sql, parameters)];
    }

    private sealed class FixedClock : IBusinessClock
    {
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => UnplannedReceiptServiceTests.Today;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }
}
