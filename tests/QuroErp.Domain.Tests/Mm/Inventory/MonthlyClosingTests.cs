using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Domain.Tests.Mm.Inventory;

/// <summary>
/// The month total average closing (MM closing.md): target month, checks, the month average of item A in warehouses W1 and W2, the
/// cost adjustment lines and the edited differences (MM-BR-401~421). Prices have 4 decimals, amounts 2 (USD).
/// </summary>
public class MonthlyClosingTests
{
    private const long A = 1;
    private const long W1 = 10;
    private const long W2 = 20;
    private static readonly Dictionary<long, decimal> NoPrices = [];

    // October: 10 in W1 at 10 and 10 in W2 at 13, 4 issued from W1 at the moving average 10, 2 moved from W2 to W1 at 11.5
    private static List<ClosingMovement> October() =>
    [
        Move(1, W1, "GR", 10, 10, 100),
        Move(2, W2, "GR", 10, 13, 130),
        Move(3, W1, "GI", -4, 10, -40),
        Move(4, W2, "TR", -2, 11.5m, -23),
        Move(5, W1, "TR", 2, 11.5m, 23),
    ];

    private static ClosingMovement Move(
        long id, long warehouse, string type, decimal qty, decimal prc, decimal amount, long item = A, bool? increase = null, decimal? original = null) =>
        new(id, item, item == A ? "A" : "B", warehouse, warehouse == W1 ? "W1" : "W2", type, qty, prc, amount, increase ?? qty > 0, original);

    private static ClosingCalculation Calculate(
        IReadOnlyList<ClosingMovement> movements, IReadOnlyCollection<ClosingOpening>? openings = null, Dictionary<long, decimal>? prices = null) =>
        MonthlyClosing.Calculate(openings ?? [], movements, prices ?? NoPrices, 4, 2);

    [Theory, Trait("Id", "MM-UT-401"), Trait("Rule", "MM-BR-401")]
    [InlineData("202610", "2026-08-15", "202610")]
    [InlineData(null, "2026-08-15", "202608")]
    public void TargetMonth_IsCloseYearMonth_OrTheEarliestMovementMonth(string? close, string earliest, string expected)
    {
        MonthlyClosing.TargetMonth(close, DateOnly.Parse(earliest, System.Globalization.CultureInfo.InvariantCulture)).Should().Be(expected);
    }

    [Fact, Trait("Id", "MM-UT-401"), Trait("Rule", "MM-BR-401")]
    public void TargetMonth_NoClosedMonthAndNoMovement_ThrowsMmE401()
    {
        var act = () => MonthlyClosing.TargetMonth(null, null);

        act.Should().Throw<DomainException>().Which.Code.Should().Be("MM-E-401");
    }

    [Fact, Trait("Id", "MM-UT-402"), Trait("Rule", "MM-BR-402")]
    public void EnsurePastMonth_OnlyAMonthBeforeTheCurrentMonth()
    {
        var today = new DateOnly(2026, 11, 1);

        ((Action)(() => MonthlyClosing.EnsurePastMonth("202610", today))).Should().NotThrow();
        var current = () => MonthlyClosing.EnsurePastMonth("202611", today);
        var future = () => MonthlyClosing.EnsurePastMonth("202612", today);

        current.Should().Throw<DomainException>().Which.Args.Should().Equal("2026-11");
        future.Should().Throw<DomainException>().Which.Code.Should().Be("MM-E-402");
    }

    [Fact, Trait("Id", "MM-UT-406"), Trait("Rule", "MM-BR-406")]
    public void LastClosedAndNextTargetMonth()
    {
        MonthlyClosing.LastClosedMonth("202601").Should().Be("202512");
        MonthlyClosing.LastClosedMonth(null).Should().BeNull();
        MonthlyClosing.NextTargetMonth(null, null).Should().BeNull();
        MonthlyClosing.NextTargetMonth(null, new DateOnly(2026, 3, 9)).Should().Be("202603");
        MonthlyClosing.Display("202603").Should().Be("2026-03");
        MonthlyClosing.Parse("2026-03").Should().Be("202603");
        MonthlyClosing.Parse("202603").Should().Be("202603");
        MonthlyClosing.Parse("2026-13").Should().BeNull();
    }

    [Fact, Trait("Id", "MM-UT-409"), Trait("Id", "MM-UT-412"), Trait("Rule", "MM-BR-409"), Trait("Rule", "MM-BR-412")]
    public void Calculate_MonthTotalAverage_OverAllWarehouses_IssuesAtThePrice_ReceiptsAtTheirAmount()
    {
        var result = Calculate(October());

        result.PeriodAverages.Should().BeEquivalentTo(new Dictionary<long, PeriodAverage>
        {
            [1] = new(11.5m, 100m),
            [2] = new(11.5m, 130m),
            [3] = new(11.5m, -46m),
            [4] = new(11.5m, -23m),
            [5] = new(11.5m, 23m),
        });
        result.Rows.Select(r => (r.WarehouseCode, r.BasQty, r.RcptQty, r.RcptAmt, r.IssueQty, r.IssueAmt, r.BalQty, r.BalAmt, r.PeriodAvgPrc))
            .Should().Equal(("W1", 0m, 12m, 123m, 4m, 46m, 8m, 77m, 11.5m), ("W2", 0m, 10m, 130m, 2m, 23m, 8m, 107m, 11.5m));
    }

    [Fact, Trait("Id", "MM-UT-412"), Trait("Rule", "MM-BR-412")]
    public void Calculate_RoundsThePriceToPriceDecimals_AndEachIssueToAmountDecimals_TheRestStaysInStock()
    {
        // (100 + 0.01) / 3 = 33.336666… → 33.3367; 1 issued = 33.34; closing 100.01 − 33.34 = 66.67
        var result = Calculate([Move(1, W1, "GR", 3, 33.3367m, 100.01m), Move(2, W1, "DN", -1, 33.3367m, -33.3367m)]);

        result.PeriodAverages[2].Should().Be(new PeriodAverage(33.3367m, -33.34m));
        result.Rows.Single().BalAmt.Should().Be(66.67m);
    }

    [Fact, Trait("Id", "MM-UT-409"), Trait("Rule", "MM-BR-409")]
    public void Calculate_TheOpeningIsThePreviousConfirmedClosing()
    {
        var openings = new[] { new ClosingOpening(A, "A", W1, "W1", 5, 60), new ClosingOpening(A, "A", W2, "W2", 5, 40) };

        // (100 + 150) / (10 + 10) = 12.5
        var result = Calculate([Move(1, W1, "GR", 10, 15, 150), Move(2, W2, "GI", -2, 10, -20)], openings);

        result.PeriodAverages[2].Should().Be(new PeriodAverage(12.5m, -25m));
        result.Rows.Select(r => (r.WarehouseCode, r.BasQty, r.BasAmt, r.BalQty, r.BalAmt)).Should().Equal(("W1", 5m, 60m, 15m, 210m), ("W2", 5m, 40m, 3m, 15m));
    }

    [Fact, Trait("Id", "MM-UT-410"), Trait("Rule", "MM-BR-410")]
    public void Calculate_PriceDifferenceAndVendorReturnAreReceipts_SalesReturnAndTransferAreNot()
    {
        var result = Calculate(
        [
            Move(1, W1, "GR", 10, 10, 100),
            Move(2, W1, "PV", 0, 0, 20, increase: false),
            Move(3, W1, "VR", -2, 10, -20),
            Move(4, W1, "DN", -5, 12, -60),
            // A sales return of an issue of a closed month comes back at that month's price; one of this month at this month's price
            Move(5, W1, "RT", 1, 12, 12, original: 9m),
            Move(6, W1, "RT", 1, 12, 12),
        ]);

        // (100 + 20 − 20) / (10 − 2) = 12.5
        result.PeriodAverages[5].Should().Be(new PeriodAverage(12.5m, 9m));
        result.PeriodAverages[6].Should().Be(new PeriodAverage(12.5m, 12.5m));
        result.PeriodAverages[2].Amt.Should().Be(20m);
        result.Lines.Single().Should().Be(new CostAdjustmentLineValues(A, 3m, 36m, 12.5m, 41m, 5m, 5m));
    }

    [Fact, Trait("Id", "MM-UT-410"), Trait("Rule", "MM-BR-410")]
    public void Calculate_AStockCountReversal_StaysOnItsOriginalsSide()
    {
        // The count increase of 2 at 13 and its reversal are receipts: (100 + 26 − 26) / 10 = 10
        var result = Calculate([Move(1, W1, "GR", 10, 10, 100), Move(2, W1, "CT", 2, 13, 26), Move(3, W1, "CT", -2, 13, -26, increase: true)]);

        result.PeriodAverages[3].Should().Be(new PeriodAverage(10m, -26m));
        result.Lines.Should().BeEmpty("nothing was issued at the month average");
    }

    [Fact, Trait("Id", "MM-UT-411"), Trait("Rule", "MM-BR-411")]
    public void Calculate_NoQtyToAverage_UsesTheLastConfirmedPrice_ElseTheReceipts_ElseTheLastMovingAverage()
    {
        // A receipt cancelled in the month leaves no qty
        List<ClosingMovement> cancelled = [Move(1, W1, "GR", 5, 10, 50), Move(2, W1, "GR", -5, 10, -50, increase: true)];
        Calculate(cancelled, prices: new() { [A] = 7m }).PeriodAverages[1].Prc.Should().Be(7m);
        Calculate(cancelled).PeriodAverages[1].Prc.Should().Be(10m, "no confirmed price: the month's last moving average cost");

        // An opening below zero (migrated) with a receipt: receipts / receipt qty
        var openings = new[] { new ClosingOpening(A, "A", W1, "W1", -8, -80) };
        Calculate([Move(1, W1, "GR", 4, 12, 48)], openings).PeriodAverages[1].Prc.Should().Be(12m);
    }

    [Fact, Trait("Id", "MM-UT-417"), Trait("Rule", "MM-BR-417")]
    public void Calculate_OneLinePerItemThatIssued_TransfersLeftOut()
    {
        var result = Calculate([.. October(), Move(6, W1, "GR", 1, 9, 9, item: 2)]);

        result.Lines.Should().Equal(new CostAdjustmentLineValues(A, 4m, 40m, 11.5m, 46m, 6m, 16m));
    }

    [Fact, Trait("Id", "MM-UT-407"), Trait("Rule", "MM-BR-407")]
    public void EnsureNoNegativeEnding_ListsEveryItemAndWarehouseBelowZero()
    {
        var result = Calculate([Move(1, W1, "GR", 1, 10, 10), Move(2, W2, "GI", -3, 10, -30)]);

        var act = () => MonthlyClosing.EnsureNoNegativeEnding(result.Rows);

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(e => e.Code == "MM-E-407" && (string)e.Args[0] == "A / W2: -3");
    }

    [Fact, Trait("Id", "MM-UT-408"), Trait("Rule", "MM-BR-408")]
    public void EnsureReconciled_AnyDifference_ThrowsMmE408WithTheList()
    {
        ((Action)(() => MonthlyClosing.EnsureReconciled([]))).Should().NotThrow();
        var act = () => MonthlyClosing.EnsureReconciled([new StockReconciliationDiff("A", "W1", 5, 4), new StockReconciliationDiff("B", "", 2, 3)]);

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(e => e.Code == "MM-E-408" && (string)e.Args[0] == "A / W1: 5, 4, B / : 2, 3");
    }

    [Fact, Trait("Id", "MM-UT-418"), Trait("Rule", "MM-BR-418")]
    public void SameLines_AnyComputedValueOrItemDiffers_IsFalse()
    {
        var line = new CostAdjustmentLineValues(A, 4m, 40m, 11.5m, 46m, 6m, 16m);

        MonthlyClosing.SameLines([line], [line with { EndingQty = 99m }]).Should().BeTrue("the closing qty is shown, not compared");
        MonthlyClosing.SameLines([line], [line with { IssueQty = 5m }]).Should().BeFalse();
        MonthlyClosing.SameLines([line], [line with { PeriodAvgPrc = 11.6m }]).Should().BeFalse();
        MonthlyClosing.SameLines([line], [line, line with { ItemId = 2 }]).Should().BeFalse();
        MonthlyClosing.SameLines([line], [line with { ItemId = 2 }]).Should().BeFalse();
    }

    [Fact, Trait("Id", "MM-UC-008-T02"), Trait("Id", "MM-UT-421"), Trait("Rule", "MM-BR-421")]
    public void ApplyAdjustments_PutsTheEditedDifference_IntoTheWarehouseWithTheMostClosingQty_FirstCodeOnATie()
    {
        var rows = Calculate(October()).Rows;

        // Both warehouses end with 8: W1 comes first. Computed 6, edited 10: the stock keeps 4 less
        var (adjusted, warehouses) = MonthlyClosing.ApplyAdjustments(rows, [(A, 6m, 10m)]);

        adjusted.Select(r => (r.WarehouseCode, r.BalAmt)).Should().Equal(("W1", 73m), ("W2", 107m));
        warehouses.Should().Equal(new Dictionary<long, long> { [A] = W1 });
        MonthlyClosing.ApplyAdjustments(rows, [(A, 6m, 6m)]).DiffWarehouses.Should().BeEmpty("a line that was not edited changes nothing");

        var more = rows.Select(r => r.WarehouseId == W2 ? r with { BalQty = 9m } : r).ToList();
        MonthlyClosing.ApplyAdjustments(more, [(A, 6m, 5m)]).Rows.Select(r => r.BalAmt).Should().Equal(77m, 108m);
    }

    [Fact, Trait("Id", "MM-UT-420"), Trait("Id", "MM-UT-421"), Trait("Rule", "MM-BR-420"), Trait("Rule", "MM-BR-421")]
    public void EnsureEditable_NeedsTheSetting_AReason_AndAClosingQtyAboveZero()
    {
        Code(() => MonthlyClosing.EnsureEditable(false, 6, 10, "freight", 16, "A")).Should().Be("MM-E-420");
        Code(() => MonthlyClosing.EnsureEditable(true, 6, 10, " ", 16, "A")).Should().Be("MM-E-421");
        Code(() => MonthlyClosing.EnsureEditable(true, 6, 10, "freight", 0, "A")).Should().Be("MM-E-422");
        Code(() => MonthlyClosing.EnsureEditable(true, 6, 10, "freight", 16, "A")).Should().BeNull();
        Code(() => MonthlyClosing.EnsureEditable(true, 6, 6, null, 16, "A")).Should().BeNull("going back to the computed amount needs no reason");
    }

    [Fact, Trait("Id", "MM-UT-413"), Trait("Rule", "MM-BR-413")]
    public void CostReplay_StartsFromTheConfirmedClosing_IssuesTakeTheNewMovingAverage_ReceiptsKeepTheirPrice()
    {
        // Closing 16 for 180 (the edited closing of MM-UT-421 plus W2): cost 11.25
        var start = CostReplay.Start(A, "A", 16, 180, 11.5m);

        var (changed, item) = CostReplay.Run(start,
        [
            new ReplayMovement(11, "GI", -6, 11.5m, -69m, null),
            new ReplayMovement(12, "GR", 4, 15m, 60m, null),
            new ReplayMovement(13, "GI", 6, 11.5m, 69m, 11),
        ]);

        changed.Should().Equal(new ReplayedMovement(11, 11.25m, -67.5m), new ReplayedMovement(13, 11.25m, 67.5m));
        // 180 − 67.5 = 112.5 for 10; + 60 for 14 → 172.5 / 14; the issue reversal comes back at the issue's price
        item.Should().Be(new ReplayedItem(20m, 240m, 172.5m / 14m));
    }

    [Fact, Trait("Id", "MM-UT-413"), Trait("Rule", "MM-BR-413")]
    public void CostReplay_AtZeroOrLess_StartsAtTheMonthPrice_AndAReversalOfAClosedMonthKeepsItsValues()
    {
        var start = CostReplay.Start(A, "A", 0, 0, 9m);

        var (changed, item) = CostReplay.Run(start, [new ReplayMovement(21, "GR", -2, 8m, -16m, 5), new ReplayMovement(22, "DN", -1, 3m, -3m, null)]);

        changed.Should().Equal(new ReplayedMovement(22, 9m, -9m));
        item.Should().Be(new ReplayedItem(-3m, -25m, 9m));
    }

    [Fact, Trait("Id", "MM-UT-416"), Trait("Rule", "MM-BR-416")]
    public void CostAdjustmentNumber_IsCaYymmAndFourDigits()
    {
        DocumentNumberFormat.CostAdjustment.Next(new DateOnly(2026, 10, 1), null).Should().Be("CA26100001");
        DocumentNumberFormat.CostAdjustment.Next(new DateOnly(2026, 10, 1), "CA26100009").Should().Be("CA26100010");
    }

    private static string? Code(Action act)
    {
        try
        {
            act();
            return null;
        }
        catch (DomainException e)
        {
            return e.Code;
        }
    }
}
