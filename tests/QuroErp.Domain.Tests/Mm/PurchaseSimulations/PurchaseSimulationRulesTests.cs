using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.PurchaseSimulations;

namespace QuroErp.Domain.Tests.Mm.PurchaseSimulations;

/// <summary>Purchase simulation rules (MM-UC-002, docs/business-rules/MM/purchase-simulation.md).</summary>
public class PurchaseSimulationRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);

    private static SimulationItem Item(long id = 1, decimal rop = 10m, decimal onhand = 0m) => new(id, "I" + id, "Bolt", "A", rop, onhand);

    private static string CodeOf(Action act) => act.Should().Throw<DomainException>().Which.Code;

    [Theory, Trait("Id", "MM-UT-501"), Trait("Rule", "MM-BR-501")]
    [InlineData("INVENTORY", 1, true)]
    [InlineData("INVENTORY", 0, false)]
    [InlineData("INVENTORY", null, false)]
    [InlineData("SERVICE", 5, false)]
    [InlineData("KIT", 5, false)]
    [InlineData("SET", 5, false)]
    [InlineData(null, 5, false)]
    public void IsTarget_StockItemsWithAReorderPoint(string? type, int? rop, bool expected) =>
        PurchaseSimulationRules.IsTarget(type, rop).Should().Be(expected);

    [Theory, Trait("Id", "MM-UT-501"), Trait("Rule", "MM-BR-501")]
    [InlineData(null, "Y")]
    [InlineData(" ", "Y")]
    [InlineData("n", "N")]
    [InlineData("ALL", null)]
    public void ValidFlagFilter_DefaultsToInUse_AllReadsBoth(string? value, string? expected) =>
        PurchaseSimulationRules.ValidFlagFilter(value).Should().Be(expected);

    [Fact, Trait("Id", "MM-UT-502"), Trait("Rule", "MM-BR-502")]
    public void Sales_ByMonth_CreditMemosSubtract_VoidAndOtherMonthsDoNotCount()
    {
        SimulationSale[] sales =
        [
            new(1, new(2026, 10, 1), "IV", "OP", 3m),
            new(1, new(2026, 10, 31), "IV", "CL", 2m),
            new(1, new(2026, 11, 15), "IV", "OP", 7m),
            new(1, new(2026, 11, 20), "CM", "OP", 1m),
            new(1, new(2026, 11, 21), "CM", "OP", -2m),
            new(1, new(2026, 12, 8), "IV", "OP", 4m),
            new(1, new(2026, 12, 2), "IV", "VO", 100m),
            new(1, new(2026, 12, 9), "IV", "OP", 50m),
            new(1, new(2026, 9, 30), "IV", "OP", 60m),
        ];

        var row = PurchaseSimulationRules.Calculate([Item()], sales, [], [], 0m, Today).Single();

        (row.M2Qty, row.M1Qty, row.M0Qty, row.SalesTotalQty).Should().Be((5m, 4m, 4m, 13m));
    }

    [Fact, Trait("Id", "MM-UT-502"), Trait("Rule", "MM-BR-502")]
    public void Months_AreTheMonthBeforeLast_LastAndThisMonthToToday()
    {
        PurchaseSimulationRules.MonthsOf(new(2026, 1, 31)).Should().Be(new SalesMonths(new(2025, 11, 1), new(2025, 12, 1), new(2026, 1, 1), new(2026, 1, 31)));
    }

    [Fact, Trait("Id", "MM-UT-503"), Trait("Rule", "MM-BR-503")]
    public void OpenSo_IsTheUnshippedQuantity_NeverBelowZeroPerLine()
    {
        SimulationOpenLine[] lines = [new(1, 10m, 4m), new(1, 5m, 8m), new(1, 3m, 0m), new(2, 9m, 0m)];

        var row = PurchaseSimulationRules.Calculate([Item()], [], lines, [], 0m, Today).Single();

        row.OpenSoQty.Should().Be(9m);
    }

    [Fact, Trait("Id", "MM-UT-504"), Trait("Rule", "MM-BR-504")]
    public void OpenPo_IsTheUnreceivedQuantity_NeverBelowZeroPerLine()
    {
        SimulationOpenLine[] lines = [new(1, 10m, 3m), new(1, 2m, 5m)];

        var row = PurchaseSimulationRules.Calculate([Item()], [], [], lines, 0m, Today).Single();

        (row.OpenPoQty, PurchaseSimulationRules.OpenQty(new(1, 2m, 5m))).Should().Be((7m, 0m));
    }

    [Theory, Trait("Id", "MM-UT-505"), Trait("Rule", "MM-BR-505")]
    [InlineData(10, 0, 10)]
    [InlineData(10, 15, 12)]
    [InlineData(7, 10, 8)]
    [InlineData(3, 50, 5)]
    [InlineData(10, -15, 9)]
    public void OffsetRop_RoundsUpToAWholeNumber(int rop, int offset, int expected) =>
        PurchaseSimulationRules.OffsetRop(rop, offset).Should().Be(expected);

    [Theory, Trait("Id", "MM-UT-506"), Trait("Rule", "MM-BR-506")]
    [InlineData(10, 4, 0, 0, 6)]
    [InlineData(10, 4, 3, 0, 3)]
    [InlineData(10, 4, 3, 5, 8)]
    [InlineData(10, 12, 0, 0, 0)]
    [InlineData(10, 4.5, 0, 0, 6)]
    [InlineData(10, -3, 0, 0, 13)]
    public void EstimatedPo_IsTheShortageOfTheBase_RoundedUp_NeverBelowZero(
        decimal baseQty, decimal onhand, decimal openPo, decimal openSo, decimal expected) =>
        PurchaseSimulationRules.EstimatedPoQty(baseQty, onhand, openPo, openSo).Should().Be(expected);

    [Fact, Trait("Id", "MM-UT-506"), Trait("Rule", "MM-BR-506"), Trait("Id", "MM-UT-505")]
    public void Calculate_FillsEveryColumnOfTheRow()
    {
        var row = PurchaseSimulationRules.Calculate(
            [Item(rop: 10m, onhand: 4m)], [], [new(1, 5m, 0m)], [new(1, 3m, 1m)], 15m, Today).Single();

        row.Should().Be(new SimulationSource(1, "I1", "Bolt", "A", 0m, 0m, 0m, 0m, 5m, 2m, 10m, 12m, 4m, 1m, 11m, 11m));
    }

    [Fact, Trait("Id", "MM-UT-507"), Trait("Rule", "MM-BR-507")]
    public void Order_LineWithAQuantityOfZeroOrLess_IsRefused_WithItsLineNumber()
    {
        var zero = () => PurchaseSimulationRules.EnsureOrderable(9, [new(1, 5m), new(2, 0m)]);
        var negative = () => PurchaseSimulationRules.EnsureOrderable(9, [new(1, -1m)]);

        var error = zero.Should().Throw<DomainException>().Which;
        (error.Code, error.Args.Single()).Should().Be((PurchaseSimulationRules.OrderQtyCode, (object)2));
        CodeOf(negative).Should().Be("MM-E-507");
        FluentActions.Invoking(() => PurchaseSimulationRules.EnsureOrderable(9, [new(1, 0.5m)])).Should().NotThrow();
    }

    [Fact, Trait("Id", "MM-UT-508"), Trait("Rule", "MM-BR-508")]
    public void Order_WithoutVendorOrLines_IsNotCreated()
    {
        var noVendor = () => PurchaseSimulationRules.EnsureOrderable(null, [new(1, 5m)]);
        var zeroVendor = () => PurchaseSimulationRules.EnsureOrderable(0, [new(1, 5m)]);
        var noLines = () => PurchaseSimulationRules.EnsureOrderable(9, []);

        noVendor.Should().Throw<DomainException>().Which.Args.Should().Equal("VendorId");
        CodeOf(zeroVendor).Should().Be("Common-E-005");
        noLines.Should().Throw<DomainException>().Which.Args.Should().Equal("Lines");
    }

    [Fact, Trait("Id", "MM-UT-509"), Trait("Rule", "MM-BR-509")]
    public void Export_HoldsOnlyRowsWithARecommendedQuantity()
    {
        var rows = PurchaseSimulationRules.Calculate([Item(1, 10m, 4m), Item(2, 10m, 10m), Item(3, 10m, 20m)], [], [], [], 0m, Today);

        PurchaseSimulationRules.ExportRows(rows).Select(r => (r.ItemId, r.EstimatedPoQty)).Should().Equal((1L, 6m));
    }

    [Fact, Trait("Id", "MM-UT-510"), Trait("Rule", "MM-BR-510")]
    public void Save_NeedsALine_AndAllowsZeroButNotNegativeQuantities()
    {
        var none = () => PurchaseSimulationRules.EnsureSavable([], requireLines: true);
        var negative = () => PurchaseSimulationRules.EnsureSavable([0m, -1m], requireLines: true);

        CodeOf(none).Should().Be("Common-E-005");
        negative.Should().Throw<DomainException>().Which.Args.Should().Equal(2);
        FluentActions.Invoking(() => PurchaseSimulationRules.EnsureSavable([0m, 3m], requireLines: true)).Should().NotThrow();
        DocumentNumberFormat.PurchaseSimulation.Next(Today, null).Should().Be("PS26120000000001");
    }

    [Fact, Trait("Id", "MM-UT-512"), Trait("Rule", "MM-BR-512")]
    public void Change_MayDeleteEveryLine_ButNotSetANegativeQuantity()
    {
        FluentActions.Invoking(() => PurchaseSimulationRules.EnsureSavable([], requireLines: false)).Should().NotThrow();
        CodeOf(() => PurchaseSimulationRules.EnsureSavable([-0.1m], requireLines: false)).Should().Be("MM-E-507");
    }
}
