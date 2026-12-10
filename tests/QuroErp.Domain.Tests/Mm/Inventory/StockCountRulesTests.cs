using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Domain.Tests.Mm.Inventory;

/// <summary>Stock count rules (MM stock-count.md MM-BR-303~307, lot.md MM-BR-358).</summary>
public class StockCountRulesTests
{
    [Fact, Trait("Id", "MM-UT-305"), Trait("Rule", "MM-BR-305")]
    public void EnsureLine_ACountQtyBelowZero_IsMmE305_AndZeroPasses()
    {
        var error = FluentActions.Invoking(() => StockCountRules.EnsureLine(2, 7, "BOLT", ItemStock.Inventory, -1m))
            .Should().Throw<DomainException>().Which;

        error.Code.Should().Be(StockCountRules.NegativeQtyCode);
        error.Args.Should().Equal(2, "BOLT");
        FluentActions.Invoking(() => StockCountRules.EnsureLine(2, 7, "BOLT", ItemStock.Inventory, 0m)).Should().NotThrow();
    }

    [Theory, Trait("Id", "MM-UT-306"), Trait("Rule", "MM-BR-306"), Trait("Rule", "MM-BR-008")]
    [InlineData(ItemStock.Service)]
    [InlineData(ItemStock.Kit)]
    public void EnsureLine_AServiceOrAKit_IsMmE306(string type)
    {
        var error = FluentActions.Invoking(() => StockCountRules.EnsureLine(1, 7, "X1", type, 1m)).Should().Throw<DomainException>().Which;

        error.Code.Should().Be(StockCountRules.ItemCode);
        error.Args.Should().Equal(1, "X1");
    }

    [Fact, Trait("Id", "MM-UT-306"), Trait("Rule", "MM-BR-306")]
    public void EnsureLine_AnItemNotInTheMaster_IsMmE306_WithTheAskedId()
    {
        var error = FluentActions.Invoking(() => StockCountRules.EnsureLine(3, 99, null, null, 1m)).Should().Throw<DomainException>().Which;

        error.Code.Should().Be(StockCountRules.ItemCode);
        error.Args.Should().Equal(3, "99");
    }

    [Theory, Trait("Id", "MM-UT-306"), Trait("Rule", "MM-BR-306")]
    [InlineData(ItemStock.Inventory)]
    [InlineData(ItemStock.Set)]
    [InlineData(null)]
    public void IsCountable_AnItemWithItsOwnStock_IsCounted(string? type)
    {
        StockCountRules.IsCountable(type).Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UT-358"), Trait("Rule", "MM-BR-358")]
    public void EnsureKeysOnce_TheSameItemLocationAndLotTwice_IsMmE358_OnTheSecondLine()
    {
        var error = FluentActions.Invoking(() => StockCountRules.EnsureKeysOnce(
            [(1, "BOLT", 7, 10, 20), (2, "BOLT", 7, 11, 20), (3, "BOLT", 7, 10, 21), (4, "BOLT", 7, 10, 20)]))
            .Should().Throw<DomainException>().Which;

        error.Code.Should().Be(StockCountRules.DuplicateKeyCode);
        error.Args.Should().Equal(4, "BOLT");
    }

    [Theory, Trait("Id", "MM-UT-303"), Trait("Rule", "MM-BR-303")]
    [InlineData(5, 50, 7, 12.345, 2, 2, 24.69, 74.69)]
    [InlineData(5, 50, 2, 12.345, 2, -3, -37.04, 12.96)]
    [InlineData(0, 0, 3, 10, 0, 3, 30, 30)]
    public void Amounts_TheDifferenceAtTheMovingAverageCost_RoundedToTheBaseCurrency(
        decimal oldQty, decimal oldAmt, decimal newQty, decimal cost, int decimals, decimal difQty, decimal difAmt, decimal newAmt)
    {
        StockCountRules.Amounts(oldQty, oldAmt, newQty, cost, decimals)
            .Should().Be(new StockCountAmounts(oldQty, oldAmt, newQty, newAmt, difQty, difAmt, cost));
    }

    [Fact, Trait("Id", "MM-UT-304"), Trait("Rule", "MM-BR-304")]
    public void Moves_OnlyALineWithADifference()
    {
        StockCountRules.Moves(StockCountRules.Amounts(4m, 40m, 4m, 10m, 2)).Should().BeFalse();
        StockCountRules.Moves(StockCountRules.Amounts(4m, 40m, 5m, 10m, 2)).Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UT-307"), Trait("Rule", "MM-BR-307")]
    public void EnsureUnchanged_AChangedCount_IsMmE307_WithItsNumber()
    {
        var error = FluentActions.Invoking(() => StockCountRules.EnsureUnchanged(false, "CT2611000001")).Should().Throw<DomainException>().Which;

        error.Code.Should().Be(StockCountRules.SavedCode);
        error.Args.Should().Equal("CT2611000001");
        FluentActions.Invoking(() => StockCountRules.EnsureUnchanged(true, "CT2611000001")).Should().NotThrow();
    }
}
