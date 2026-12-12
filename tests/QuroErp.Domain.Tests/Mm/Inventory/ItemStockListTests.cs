using FluentAssertions;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Domain.Tests.Mm.Inventory;

/// <summary>Item stock list rules MM-BR-651, MM-BR-652, MM-BR-654 (MM-UC-009).</summary>
public class ItemStockListTests
{
    [Theory, Trait("Id", "MM-UT-651"), Trait("Rule", "MM-BR-651")]
    [InlineData(StockViewOption.Minus, -1, true)]
    [InlineData(StockViewOption.Minus, 0, false)]
    [InlineData(StockViewOption.Zero, 0, true)]
    [InlineData(StockViewOption.Zero, -1, false)]
    [InlineData(StockViewOption.Zero, 1, false)]
    [InlineData(StockViewOption.MinusZero, -1, true)]
    [InlineData(StockViewOption.MinusZero, 0, true)]
    [InlineData(StockViewOption.MinusZero, 0.5, false)]
    [InlineData(StockViewOption.All, -5, true)]
    // AS IS read All as on hand < 100000 — defect fixed
    [InlineData(StockViewOption.All, 100000, true)]
    public void RangeOf_TheStockOption_HoldsTheOnHand(StockViewOption option, double onhand, bool shown)
    {
        ItemStockListRules.RangeOf(option).Contains((decimal)onhand).Should().Be(shown);
    }

    [Theory, Trait("Id", "MM-UT-651"), Trait("Rule", "MM-BR-651")]
    [InlineData(null, "Y")]
    [InlineData(" ", "Y")]
    [InlineData("n", "N")]
    [InlineData("Y", "Y")]
    [InlineData("ALL", null)]
    public void ValidFlagOf_DefaultsToY_AndAnyOtherValueIsEveryItem(string? given, string? expected)
    {
        ItemStockListRules.ValidFlagOf(given).Should().Be(expected);
    }

    [Theory, Trait("Id", "MM-UT-651"), Trait("Rule", "MM-BR-651")]
    [InlineData(null, 2000)]
    [InlineData(0, 2000)]
    [InlineData(-3, 2000)]
    [InlineData(50, 50)]
    public void RowsOf_DefaultsTo2000(int? given, int expected)
    {
        ItemStockListRules.RowsOf(given).Should().Be(expected);
    }

    [Theory, Trait("Id", "MM-UT-654"), Trait("Rule", "MM-BR-654")]
    [InlineData(null, 2000, 0, 100)]
    [InlineData(0, 2000, 0, 100)]
    [InlineData(-1, 2000, 0, 100)]
    [InlineData(1, 2000, 0, 100)]
    [InlineData(3, 2000, 200, 100)]
    [InlineData(20, 2000, 1900, 100)]
    // Past the most rows: no row
    [InlineData(21, 2000, 2000, 0)]
    // The page that reaches the most rows is short
    [InlineData(2, 150, 100, 50)]
    [InlineData(1, 30, 0, 30)]
    [InlineData(int.MaxValue, 2000, 2000, 0)]
    public void PageOf_IsAPageOf100RowsInsideTheMostRows(int? page, int rows, int offset, int limit)
    {
        ItemStockListRules.PageSize.Should().Be(100);
        ItemStockListRules.PageOf(page, rows).Should().Be((offset, limit));
    }

    [Fact, Trait("Id", "MM-UT-652"), Trait("Rule", "MM-BR-652")]
    public void SalesMonth_IsTheMonthOfTheSearchDay()
    {
        ItemStockListRules.SalesMonthOf(new DateOnly(2026, 2, 14)).Should().Be((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)));
        ItemStockListRules.SalesMonthOf(new DateOnly(2026, 12, 31)).Should().Be((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)));
    }

    [Fact, Trait("Id", "MM-UT-651"), Trait("Rule", "MM-BR-651")]
    public void Order_IsItemClassThenItemCode()
    {
        ItemStockListRow[] rows = [Row("B2", "HW"), Row("A1", "HW"), Row("Z9", null), Row("C1", "CB")];

        ItemStockListRules.Order(rows).Select(r => r.ItemCd).Should().Equal("Z9", "C1", "A1", "B2");
    }

    private static ItemStockListRow Row(string itemCd, string? itemClass) =>
        new(1, itemCd, null, itemClass, false, 0m, null, null, null, 0m, null, null, false);
}
