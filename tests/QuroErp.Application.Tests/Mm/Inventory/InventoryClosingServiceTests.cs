using System.Data;
using FluentAssertions;
using QuroErp.Application.Common;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Tests.Common;
using QuroErp.Application.Tests.Common.Auth;
using QuroErp.Application.Tests.Common.DocumentNumbers;
using QuroErp.Application.Tests.Common.Posting;
using QuroErp.Contracts.Mm.Inventory;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Tests.Mm.Inventory;

/// <summary>
/// InventoryClosingService with in-memory tables (MM-UC-008, MM-UC-030). Item A moves in warehouses W1 and W2 in October 2026 as it
/// was posted at the moving average, and is issued again in November; today is 2026-12-10, so October and November can be closed.
/// The month average of October is 230 / 20 = 11.5 (MM-BR-409).
/// </summary>
public class InventoryClosingServiceTests
{
    private const long A = 1;
    private const long W1 = 10;
    private const long W2 = 20;
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly FakeInventoryClosingRepository _closing = new();
    private readonly FakeClosingSettings _settings = new();
    private readonly FakeDocumentNumbers _numbers = new();
    private readonly FakeBusinessClock _clock = new() { TodayValue = new DateOnly(2026, 12, 10) };
    private readonly FakeUnitOfWorkFactory _unitOfWork = new();
    private readonly FixedCompanyContext _company = new(7);
    private readonly RecordingPostingPublisher _posting = new();

    private InventoryClosingService Service => new(
        _closing, _settings, new DocumentNumberService(_numbers, _company), _clock, _unitOfWork, _company, _posting);

    // 10 at 10 in W1, 4 issued at 10, 10 at 13 in W2 (cost 190 / 16 = 11.875), 2 moved W2 → W1 at 11.875; in November 6 issued at 11.875
    private FakeInventoryClosingRepository.Movement Seed()
    {
        _closing.Add("2026-10-01", A, W1, "GR", 10, 10);
        var issue = _closing.Add("2026-10-02", A, W1, "GI", -4, 10);
        _closing.Add("2026-10-03", A, W2, "GR", 10, 13);
        _closing.Add("2026-10-04", A, W2, "TR", -2, 11.875m);
        _closing.Add("2026-10-04", A, W1, "TR", 2, 11.875m);
        _closing.Add("2026-11-05", A, W1, "GI", -6, 11.875m);
        return issue;
    }

    private FakeInventoryClosingRepository.Movement November => _closing.Movements.Single(m => m.Date.Month == 11);

    private Task<CalculateClosingResult> Calculate(string month = "2026-10") => Service.CalculateAsync(new CalculateClosingRequest(month), "kim", None);

    private async Task<CloseInventoryResult> CloseAsync(string month = "2026-10")
    {
        var draft = await Calculate(month);
        return await Service.CloseAsync(new CloseInventoryRequest(month, draft.CostAdjustmentId), "lee", None);
    }

    [Fact, Trait("Id", "MM-UT-406"), Trait("Rule", "MM-BR-406")]
    public async Task Get_ShowsTheLastClosedMonth_TheNextTarget_TheDraft_AndTheSetting()
    {
        (await Service.GetAsync(None)).Should().Be(new InventoryClosingDto(null, null, null, false));

        Seed();
        _settings.AllowEdit = true;
        var draft = await Calculate();
        var dto = await Service.GetAsync(None);

        dto.Should().BeEquivalentTo(new
        {
            LastClosedMonth = (string?)null,
            NextTargetMonth = "2026-10",
            Draft = new { draft.CostAdjustmentId, AdjustNo = "CA26100001", YearMonth = "2026-10" },
            AllowCostAdjustmentEdit = true,
        });
        _closing.Companies.Should().OnlyContain(c => c == 7);
    }

    [Fact, Trait("Id", "MM-UT-416"), Trait("Id", "MM-UT-417"), Trait("Id", "MM-UT-405"), Trait("Rule", "MM-BR-416"), Trait("Rule", "MM-BR-417"),
     Trait("Rule", "MM-BR-405")]
    public async Task Calculate_SavesADraftUnderTheCompanyLock_AndChangesNoMovementMonthOrCloseMonth()
    {
        Seed();

        var result = await Calculate();

        result.AdjustNo.Should().Be("CA26100001");
        var document = await Service.GetCostAdjustmentAsync(result.CostAdjustmentId, None);
        document.Should().BeEquivalentTo(new { Status = "DRAFT", YearMonth = "2026-10", CalculatedBy = "kim" });
        document.Lines.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            ItemCode = "A",
            IssueQty = 4m,
            MovingAvgAmt = 40m,
            PeriodAvgPrc = 11.5m,
            PeriodAvgAmt = 46m,
            CalcAdjustAmt = 6m,
            AdjustAmt = 6m,
            EndingQty = 16m,
            DiffWarehouseCode = (string?)null,
        });
        _closing.Locks.Should().Be(1);
        _closing.CloseYearMonth.Should().BeNull();
        _closing.MonthRows.Should().BeEmpty();
        _closing.Movements.Should().OnlyContain(m => m.PeriodAvgPrc == null && m.PeriodAvgAmt == null);
        _closing.ItemCosts.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-416"), Trait("Id", "MM-UT-420"), Trait("Rule", "MM-BR-416"), Trait("Rule", "MM-BR-420")]
    public async Task Calculate_Again_ReplacesTheDraft_WithANewNumber_AndDropsTheEditedAmount()
    {
        Seed();
        _settings.AllowEdit = true;
        var first = await Calculate();
        var line = (await Service.GetCostAdjustmentAsync(first.CostAdjustmentId, None)).Lines[0];
        await Service.UpdateLineAsync(first.CostAdjustmentId, line.LineId, new UpdateCostAdjustmentLineRequest(10, "freight", line.UpdatedAt), "kim", None);

        var second = await Calculate();

        second.AdjustNo.Should().Be("CA26100002");
        _closing.Documents.Should().ContainSingle().Which.Id.Should().Be(second.CostAdjustmentId);
        (await Service.GetCostAdjustmentAsync(second.CostAdjustmentId, None)).Lines[0].AdjustAmt.Should().Be(6m);
    }

    [Fact, Trait("Id", "MM-UT-401"), Trait("Id", "MM-UT-402"), Trait("Rule", "MM-BR-401"), Trait("Rule", "MM-BR-402")]
    public async Task Calculate_NoMovement_AnotherMonth_OrNotYetPast_IsRefused()
    {
        var none = () => Calculate();
        (await none.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-401");

        Seed();
        var other = () => Calculate("2026-11");
        await other.Should().ThrowAsync<ConcurrencyException>("the screen showed another target month");

        _clock.TodayValue = new DateOnly(2026, 10, 31);
        var current = () => Calculate();
        (await current.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-402");

        var bad = () => Calculate("10/2026");
        (await bad.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-002");
        _closing.Documents.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-408"), Trait("Rule", "MM-BR-408"), Trait("Rule", "MM-BR-605")]
    public async Task Calculate_AStockReconciliationDifference_IsRefusedWithTheList()
    {
        Seed();
        _closing.Diffs.Add(new StockReconciliationDiff("A", "W1", 5, 4));

        var act = () => Calculate();

        (await act.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(e =>
            e.Code == "MM-E-408" && (string)e.Args[0] == "A / W1: 5, 4");
        _closing.Documents.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-407"), Trait("Rule", "MM-BR-407"), Trait("Rule", "MM-BR-002")]
    public async Task Calculate_AWarehouseEndingBelowZero_IsRefused_WhateverTheMode()
    {
        // ALLOW_IN_MONTH let W2 go below zero on the day; the month still ends below zero
        _closing.Add("2026-10-01", A, W1, "GR", 5, 10);
        _closing.Add("2026-10-02", A, W2, "GI", -1, 10);

        var act = () => Calculate();

        (await act.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(e =>
            e.Code == "MM-E-407" && (string)e.Args[0] == "A / W2: -1");
        _closing.Documents.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UC-008-T01"), Trait("Id", "MM-UT-418"), Trait("Rule", "MM-BR-418")]
    public async Task Close_AfterAReceiptInTheMonth_Is409MmE418_AndCloses_AfterCalculatingAgain()
    {
        Seed();
        var draft = await Calculate();
        _closing.Add("2026-10-20", A, W1, "GR", 4, 12.5m);

        var stale = () => Service.CloseAsync(new CloseInventoryRequest("2026-10", draft.CostAdjustmentId), "lee", None);

        (await stale.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("MM-E-418");
        _closing.CloseYearMonth.Should().BeNull();
        _closing.MonthRows.Should().BeEmpty();

        var again = await Calculate();
        var closed = await Service.CloseAsync(new CloseInventoryRequest("2026-10", again.CostAdjustmentId), "lee", None);

        closed.Should().Be(new CloseInventoryResult("2026-10", again.AdjustNo));
        _closing.CloseYearMonth.Should().Be("202611");
        (await Service.GetCostAdjustmentAsync(again.CostAdjustmentId, None)).Should().BeEquivalentTo(new { Status = "CONFIRMED", ConfirmedBy = "lee" });
    }

    [Fact, Trait("Id", "MM-UT-402"), Trait("Id", "MM-UT-409"), Trait("Id", "MM-UT-412"), Trait("Id", "MM-UT-413"), Trait("Id", "MM-UT-404"),
     Trait("Rule", "MM-BR-402"), Trait("Rule", "MM-BR-413"), Trait("Rule", "MM-BR-404")]
    public async Task Close_FillsTheMonthAverages_SavesTheMonth_ComputesNovemberAgain_AndMovesTheCloseMonth()
    {
        var issue = Seed();

        await CloseAsync();

        issue.Should().BeEquivalentTo(new { PeriodAvgPrc = 11.5m, PeriodAvgAmt = -46m, Prc = 10m, Amount = -40m }, "the moving average of the month stays");
        _closing.MonthRows["202610"].Select(r => (r.WarehouseCode, r.BalQty, r.BalAmt)).Should().Equal(("W1", 8m, 77m), ("W2", 8m, 107m));
        // November starts at 16 for 184: 11.5
        November.Should().BeEquivalentTo(new { Prc = 11.5m, Amount = -69m, PeriodAvgPrc = (decimal?)null });
        _closing.ItemCosts[A].Should().Be((115m, 11.5m));
        _closing.CloseYearMonth.Should().Be("202611");
        _closing.Locks.Should().Be(2);
    }

    [Fact, Trait("Id", "MM-UC-008-T02"), Trait("Id", "MM-UT-421"), Trait("Id", "MM-UT-413"), Trait("Rule", "MM-BR-421"), Trait("Rule", "MM-BR-413")]
    public async Task Close_AnEditedAdjustment_GoesIntoTheWarehouseWithTheMostClosingQty_AndNovemberStartsThere()
    {
        Seed();
        _settings.AllowEdit = true;
        var draft = await Calculate();
        var line = (await Service.GetCostAdjustmentAsync(draft.CostAdjustmentId, None)).Lines[0];
        var edited = await Service.UpdateLineAsync(
            draft.CostAdjustmentId, line.LineId, new UpdateCostAdjustmentLineRequest(10m, " freight ", line.UpdatedAt), "kim", None);
        edited.Should().BeEquivalentTo(new { AdjustAmt = 10m, CalcAdjustAmt = 6m, EditReason = "freight" });

        await Service.CloseAsync(new CloseInventoryRequest("2026-10", draft.CostAdjustmentId), "lee", None);

        // W1 and W2 both end with 8: W1 (first code) keeps 4 less
        _closing.MonthRows["202610"].Select(r => (r.WarehouseCode, r.BalAmt)).Should().Equal(("W1", 73m), ("W2", 107m));
        _closing.Movements.Single(m => m.Type == "GI" && m.Date.Month == 10).PeriodAvgAmt.Should().Be(-46m, "the ledger keeps the computed amount");
        (await Service.GetCostAdjustmentAsync(draft.CostAdjustmentId, None)).Lines[0].DiffWarehouseCode.Should().Be("W1");
        // 16 for 180: 11.25
        November.Should().BeEquivalentTo(new { Prc = 11.25m, Amount = -67.5m });
        _closing.ItemCosts[A].Should().Be((112.5m, 11.25m));
    }

    // posting-events.md 5.1: W1 issued 4 at 10 (-40) valued at 11.5 (-46) and took 2 from W2 at 11.875 valued at 11.5, so W1 changes
    // by -6 - 0.75 and W2 by +0.75; together -6, the item's adjustment
    [Fact, Trait("Id", "CORE-115-T05")]
    public async Task Close_WritesMonthClosed_WithTheMonthAverageAdjustmentOfEveryItemAndWarehouse_AsStockLines()
    {
        Seed();

        var closed = await CloseAsync();

        var e = _posting.Events.Should().ContainSingle().Subject;
        e.Should().BeEquivalentTo(new
        {
            EventType = PostingEventTypes.MonthClosed,
            DocType = "CA",
            DocNo = closed.AdjustNo,
            EventDt = new DateOnly(2026, 10, 31),
        });
        e.Payload.Lines.Select(l => (l.ItemId, l.WarehouseId, l.Amt, l.BaseAmt, l.TxItem, l.SourceDocType, l.SourceDocNo)).Should().Equal(
            (A, W1, -6.75m, -6.75m, "STOCK", "CA", closed.AdjustNo),
            (A, W2, 0.75m, 0.75m, "STOCK", "CA", closed.AdjustNo));
    }

    [Fact, Trait("Id", "CORE-115-T05")]
    public async Task Close_AnEditedAdjustment_AddsItsDifferenceToTheWarehouseThatTookIt_AndCancelWritesTheOppositeLines()
    {
        Seed();
        _settings.AllowEdit = true;
        var draft = await Calculate();
        var line = (await Service.GetCostAdjustmentAsync(draft.CostAdjustmentId, None)).Lines[0];
        await Service.UpdateLineAsync(
            draft.CostAdjustmentId, line.LineId, new UpdateCostAdjustmentLineRequest(10m, "freight", line.UpdatedAt), "kim", None);
        await Service.CloseAsync(new CloseInventoryRequest("2026-10", draft.CostAdjustmentId), "lee", None);

        await Service.CancelAsync(new CancelClosingRequest("2026-10"), "park", None);

        _posting.Events.Select(e => e.EventType).Should().Equal(PostingEventTypes.MonthClosed, PostingEventTypes.MonthReopened);
        // W1 keeps 4 less (73 instead of 77): -10.75; over the item -10, the edited adjustment
        _posting.Events[0].Payload.Lines.Select(l => (l.WarehouseId, l.Amt)).Should().Equal((W1, -10.75m), (W2, 0.75m));
        _posting.Events[1].Should().BeEquivalentTo(new { DocId = draft.CostAdjustmentId, EventDt = new DateOnly(2026, 10, 31) });
        _posting.Events[1].Payload.Lines.Select(l => (l.WarehouseId, l.Amt, l.BaseAmt)).Should().Equal((W1, 10.75m, 10.75m), (W2, -0.75m, -0.75m));
    }

    [Fact, Trait("Id", "MM-UT-419"), Trait("Rule", "MM-BR-419")]
    public async Task Close_ADocumentThatIsNotTheTargetMonthsDraft_Is409MmE419_AndAConfirmedLineCannotChange()
    {
        Seed();
        var draft = await Calculate();

        var unknown = () => Service.CloseAsync(new CloseInventoryRequest("2026-10", 999), "lee", None);
        (await unknown.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("MM-E-419");

        await Service.CloseAsync(new CloseInventoryRequest("2026-10", draft.CostAdjustmentId), "lee", None);
        var line = (await Service.GetCostAdjustmentAsync(draft.CostAdjustmentId, None)).Lines[0];
        _settings.AllowEdit = true;

        var again = () => Service.CloseAsync(new CloseInventoryRequest("2026-11", draft.CostAdjustmentId), "lee", None);
        var edit = () => Service.UpdateLineAsync(draft.CostAdjustmentId, line.LineId, new UpdateCostAdjustmentLineRequest(1, "x", line.UpdatedAt), "kim", None);

        (await again.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("MM-E-419");
        (await edit.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("MM-E-419");
    }

    [Fact, Trait("Id", "MM-UT-404"), Trait("Rule", "MM-BR-404")]
    public async Task Close_AMonthTheUserDidNotConfirm_Is409()
    {
        Seed();
        var draft = await Calculate();

        var act = () => Service.CloseAsync(new CloseInventoryRequest("2026-09", draft.CostAdjustmentId), "lee", None);

        await act.Should().ThrowAsync<ConcurrencyException>();
        _closing.CloseYearMonth.Should().BeNull();
    }

    [Fact, Trait("Id", "MM-UT-420"), Trait("Id", "MM-UT-421"), Trait("Rule", "MM-BR-420"), Trait("Rule", "MM-BR-421")]
    public async Task UpdateLine_NeedsTheSetting_AReason_AClosingQty_TheBaseDecimals_AndTheLastUpdatedAt()
    {
        Seed();
        var draft = await Calculate();
        var line = (await Service.GetCostAdjustmentAsync(draft.CostAdjustmentId, None)).Lines[0];
        Task<CostAdjustmentLineDto> Edit(decimal amount, string? reason, DateTimeOffset? updatedAt = null) => Service.UpdateLineAsync(
            draft.CostAdjustmentId, line.LineId, new UpdateCostAdjustmentLineRequest(amount, reason, updatedAt ?? line.UpdatedAt), "kim", None);

        (await ((Func<Task>)(() => Edit(10, "freight"))).Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-420");
        _settings.AllowEdit = true;
        (await ((Func<Task>)(() => Edit(10, " "))).Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-421");
        (await ((Func<Task>)(() => Edit(10, new string('x', 201)))).Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-002");
        (await ((Func<Task>)(() => Edit(10.001m, "freight"))).Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-002");
        await ((Func<Task>)(() => Edit(10, "freight", line.UpdatedAt.AddSeconds(-1)))).Should().ThrowAsync<ConcurrencyException>();
        var missing = () => Service.UpdateLineAsync(draft.CostAdjustmentId, 999, new UpdateCostAdjustmentLineRequest(1, "x", line.UpdatedAt), "kim", None);
        await missing.Should().ThrowAsync<NotFoundException>();

        (await Edit(10, "freight")).AdjustAmt.Should().Be(10m);
    }

    [Fact, Trait("Id", "MM-UT-421"), Trait("Rule", "MM-BR-421")]
    public async Task UpdateLine_AnItemEndingAtZero_Is422MmE422()
    {
        _closing.Add("2026-10-01", A, W1, "GR", 5, 10);
        _closing.Add("2026-10-02", A, W1, "GI", -5, 10);
        _settings.AllowEdit = true;
        var draft = await Calculate();
        var line = (await Service.GetCostAdjustmentAsync(draft.CostAdjustmentId, None)).Lines[0];

        var act = () => Service.UpdateLineAsync(
            draft.CostAdjustmentId, line.LineId, new UpdateCostAdjustmentLineRequest(1, "freight", line.UpdatedAt), "kim", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(e => e.Code == "MM-E-422" && (string)e.Args[0] == "A");
    }

    [Fact, Trait("Id", "MM-UT-403"), Trait("Id", "MM-UT-419"), Trait("Id", "MM-UT-413"), Trait("Id", "MM-UT-405"), Trait("Rule", "MM-BR-403"),
     Trait("Rule", "MM-BR-419"), Trait("Rule", "MM-BR-413"), Trait("Rule", "MM-BR-405")]
    public async Task Cancel_TheFirstClosedMonth_ClearsIt_CancelsItsDocument_DeletesTheDraft_AndComputesFromTheStart()
    {
        Seed();
        var october = await CloseAsync();
        var novemberDraft = await Calculate("2026-11");

        var result = await Service.CancelAsync(new CancelClosingRequest("2026-10"), "park", None);

        result.Should().Be(new CancelClosingResult("2026-10"));
        _closing.CloseYearMonth.Should().BeNull();
        _closing.MonthRows.Should().BeEmpty();
        _closing.Movements.Should().OnlyContain(m => m.PeriodAvgPrc == null && m.PeriodAvgAmt == null);
        _closing.Documents.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            AdjustNo = october.AdjustNo,
            Status = "CANCELLED",
            CancelledBy = "park",
        });
        _closing.Documents.Should().NotContain(d => d.Id == novemberDraft.CostAdjustmentId);
        // Back to the moving average it was posted at
        November.Should().BeEquivalentTo(new { Prc = 11.875m, Amount = -71.25m });
        _closing.ItemCosts[A].Should().Be((118.75m, 11.875m));
        _closing.Locks.Should().Be(4);
    }

    [Fact, Trait("Id", "MM-UT-403"), Trait("Id", "MM-UT-413"), Trait("Rule", "MM-BR-403"), Trait("Rule", "MM-BR-413")]
    public async Task Cancel_ALaterMonth_GoesBackOneMonth_AndStartsFromTheClosingBeforeIt()
    {
        Seed();
        await CloseAsync();
        await CloseAsync("2026-11");
        _closing.MonthRows["202611"].Select(r => (r.WarehouseCode, r.BalQty, r.BalAmt)).Should().Equal(("W1", 2m, 8m), ("W2", 8m, 107m));
        _closing.ItemCosts[A].Should().Be((115m, 11.5m));

        await Service.CancelAsync(new CancelClosingRequest("2026-11"), "park", None);

        _closing.CloseYearMonth.Should().Be("202611");
        _closing.MonthRows.Keys.Should().Equal("202610");
        November.Should().BeEquivalentTo(new { Prc = 11.5m, Amount = -69m, PeriodAvgPrc = (decimal?)null });
        _closing.Documents.Select(d => (d.YearMonth, d.Status)).Should().Equal(("202610", "CONFIRMED"), ("202611", "CANCELLED"));
    }

    [Fact, Trait("Id", "MM-UT-403"), Trait("Id", "MM-UT-404"), Trait("Rule", "MM-BR-403"), Trait("Rule", "MM-BR-404")]
    public async Task Cancel_NoClosedMonth_OrNotTheLastOne_Is409()
    {
        Seed();
        var none = () => Service.CancelAsync(new CancelClosingRequest("2026-10"), "park", None);
        await none.Should().ThrowAsync<ConcurrencyException>();

        await CloseAsync();
        var earlier = () => Service.CancelAsync(new CancelClosingRequest("2026-09"), "park", None);
        await earlier.Should().ThrowAsync<ConcurrencyException>();
        _closing.CloseYearMonth.Should().Be("202611");
    }

    [Fact, Trait("Id", "MM-UT-419"), Trait("Rule", "MM-BR-419")]
    public async Task Search_FiltersByMonthAndStatus_NewestFirst_AndAnUnknownDocumentIs404()
    {
        Seed();
        await CloseAsync();
        await Calculate("2026-11");

        (await Service.SearchAsync(new CostAdjustmentSearchQuery(), None)).Select(d => (d.YearMonth, d.Status))
            .Should().Equal(("2026-11", "DRAFT"), ("2026-10", "CONFIRMED"));
        (await Service.SearchAsync(new CostAdjustmentSearchQuery { Status = "confirmed" }, None)).Should().ContainSingle();
        (await Service.SearchAsync(new CostAdjustmentSearchQuery { YearMonth = "2026-11" }, None)).Should().ContainSingle();
        var bad = () => Service.SearchAsync(new CostAdjustmentSearchQuery { Status = "OPEN" }, None);
        (await bad.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-002");
        var missing = () => Service.GetCostAdjustmentAsync(999, None);
        await missing.Should().ThrowAsync<NotFoundException>();
    }

    private sealed class FakeClosingSettings : IInventorySettingRepository
    {
        public bool AllowEdit { get; set; }

        public Task<InventorySettingRow?> GetAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult<InventorySettingRow?>(new InventorySettingRow("DENY", "DENY", AllowEdit, DateTimeOffset.UnixEpoch, "system"));

        public Task<InventorySettingRow?> UpdateAsync(
            string negativeStockMode, string overReceiptMode, bool allowCostAdjustmentEdit, DateTimeOffset expectedUpdatedAt, string updatedBy,
            long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
