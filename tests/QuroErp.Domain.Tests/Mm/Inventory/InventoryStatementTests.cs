using FluentAssertions;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Domain.Tests.Mm.Inventory;

/// <summary>Inventory statement rules MM-BR-657~659 (MM-UC-014, MM-UC-015).</summary>
public class InventoryStatementTests
{
    private static readonly DateOnly Day = new(2026, 11, 20);

    [Theory, Trait("Id", "MM-UT-657"), Trait("Rule", "MM-BR-657")]
    [InlineData("GR", InventoryStatementColumn.Purchase)]
    [InlineData("DN", InventoryStatementColumn.Sales)]
    [InlineData("GI", InventoryStatementColumn.Sales)]
    [InlineData("UR", InventoryStatementColumn.Other)]
    [InlineData("RT", InventoryStatementColumn.Other)]
    [InlineData("BP", InventoryStatementColumn.Other)]
    [InlineData("CT", InventoryStatementColumn.Other)]
    [InlineData("TR", InventoryStatementColumn.Other)]
    [InlineData("VR", InventoryStatementColumn.Other)]
    // Types the rule does not name go to Other, so the closing stays the ledger balance (MM-BR-659)
    [InlineData("LT", InventoryStatementColumn.Other)]
    [InlineData("BI", InventoryStatementColumn.Other)]
    [InlineData("DA", InventoryStatementColumn.Other)]
    [InlineData("DR", InventoryStatementColumn.Other)]
    public void ColumnOf_PutsEachMovementTypeInItsColumn(string movType, InventoryStatementColumn column) =>
        InventoryStatementRules.ColumnOf(movType).Should().Be(column);

    [Fact, Trait("Id", "MM-UT-657"), Trait("Rule", "MM-BR-657")]
    public void ColumnOf_APriceDifference_IsNoQtyColumn() => InventoryStatementRules.ColumnOf("PV").Should().BeNull();

    [Fact, Trait("Id", "MM-UT-657"), Trait("Rule", "MM-BR-657")]
    public void Build_ShowsIssuesPositive_NetsReversals_AndClosingIsOpeningPlusPurchaseMinusSalesPlusOther()
    {
        var item = new InventoryStatementItem(1, "BOLT", "Bolt", "HW", 10m, 55m, 30m, 2m);
        InventoryStatementMovement[] movements =
        [
            new(1, "GR", 5m), new(1, "DN", -3m), new(1, "GI", -1m), new(1, "VR", -2m), new(1, "UR", 4m), new(1, "PV", 0m),
        ];

        var row = InventoryStatementRules.Build([item], movements, detail: true).Single();

        (row.CarryOverQty, row.PurchaseQty, row.SalesQty, row.DiffQty, row.OnhandQty).Should().Be((10m, 5m, 4m, 2m, 13m));
        (row.FobAmt, row.StockAmt, row.SalesAmt).Should().Be((26m, 55m, 30m));
        (row.ItemCd, row.ItemName, row.ItemClass).Should().Be(("BOLT", "Bolt", "HW"));
    }

    [Fact, Trait("Id", "MM-UT-657"), Trait("Rule", "MM-BR-657")]
    public void Build_Summary_AddsTheItemsOfAClass_LeavesOutZeroRows_AndOrdersByClass()
    {
        InventoryStatementItem[] items =
        [
            new(1, "B1", null, "HW", 10m, 10m, 0m, 1m),
            new(2, "B2", null, "HW", 5m, 5m, 7m, null),
            new(3, "C1", null, "CB", 1m, 2m, 0m, 1m),
            new(4, "Z1", null, "ZZ", 0m, 0m, 0m, 9m),
        ];

        var rows = InventoryStatementRules.Build(items, [new(2, "GR", 3m)], detail: false);

        rows.Select(r => (r.ItemClass, r.ItemId, r.CarryOverQty, r.PurchaseQty, r.OnhandQty, r.FobAmt, r.StockAmt, r.SalesAmt))
            .Should().Equal(("CB", (long?)null, 1m, 0m, 1m, 1m, 2m, 0m), ("HW", null, 15m, 3m, 18m, 10m, 15m, 7m));
    }

    [Fact, Trait("Id", "MM-UT-658"), Trait("Rule", "MM-BR-658")]
    public void Build_Detail_HasOneRowPerItem_InItemCodeOrder()
    {
        InventoryStatementItem[] items = [new(2, "B2", "Two", "HW", 1m, 0m, 0m, null), new(1, "B1", "One", "HW", 2m, 0m, 0m, null)];

        var rows = InventoryStatementRules.Build(items, [], detail: true);

        rows.Select(r => (r.ItemId, r.ItemCd, r.OnhandQty)).Should().Equal(((long?)1, "B1", 2m), (2, "B2", 1m));
    }

    [Fact, Trait("Id", "MM-UT-659"), Trait("Rule", "MM-BR-659")]
    public void Build_ClosingEqualsOpeningPlusEveryQtyMovement_WhateverItsType()
    {
        var item = new InventoryStatementItem(1, "BOLT", null, "HW", 7m, 0m, 0m, null);
        InventoryStatementMovement[] movements =
        [
            new(1, "GR", 4m), new(1, "DN", -2m), new(1, "TR", -1m), new(1, "LT", 0m), new(1, "BI", -1m), new(1, "DR", 3m), new(1, "CT", -2m),
        ];

        var row = InventoryStatementRules.Build([item], movements, detail: true).Single();

        row.OnhandQty.Should().Be(7m + movements.Sum(m => m.Qty));
    }

    [Fact, Trait("Id", "MM-UT-604"), Trait("Rule", "MM-BR-604")]
    public void Period_IsTheFirstOfTheMonthToTheReportDate_WithoutAClosedMonth()
    {
        InventoryStatementPeriod.Of(Day, null).Should().Be(new InventoryStatementPeriod(new DateOnly(2026, 11, 1), Day, null, null));
    }

    [Theory, Trait("Id", "MM-UT-604"), Trait("Rule", "MM-BR-604")]
    [InlineData("202609", "202609", 2026, 9, 30)]
    [InlineData("202610", "202610", 2026, 10, 31)]
    // A month closed on or after the period: the month before the period is the base
    [InlineData("202611", "202610", 2026, 10, 31)]
    [InlineData("202612", "202610", 2026, 10, 31)]
    public void Period_BaseIsTheLastClosedMonthBeforeThePeriod(string closed, string baseMonth, int year, int month, int day)
    {
        var period = InventoryStatementPeriod.Of(Day, closed);

        (period.BaseYearMonth, period.BaseMonthEnd).Should().Be((baseMonth, new DateOnly(year, month, day)));
    }
}
