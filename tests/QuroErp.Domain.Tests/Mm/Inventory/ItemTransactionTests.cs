using FluentAssertions;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Domain.Tests.Mm.Inventory;

/// <summary>Item transaction rule MM-BR-819 (MM-UC-025).</summary>
public class ItemTransactionTests
{
    private static readonly DateOnly Day = new(2026, 11, 20);

    [Theory, Trait("Id", "MM-UT-819"), Trait("Rule", "MM-BR-819")]
    [InlineData("PO", 5, 5)]
    [InlineData("GR", 5, 5)]
    [InlineData("UR", 5, 5)]
    [InlineData("SO", 5, 5)]
    [InlineData("SH", 5, -5)]
    [InlineData("IV", 5, -5)]
    // A Credit Memo is stored negative (SD-BR-201) and shows +
    [InlineData("CM", -5, 5)]
    [InlineData("CT", -2, -2)]
    [InlineData("CT", 3, 3)]
    public void SignedQty_IsInStockDirection(string type, int stored, int expected) =>
        ItemTransactionRules.SignedQty(Line(type, 1, qty: stored)).Should().Be(expected);

    [Fact, Trait("Id", "MM-UC-025-T05"), Trait("Id", "MM-UT-819"), Trait("Rule", "MM-BR-819")]
    public void Transfer_IsTwoRows_SendingMinusAndReceivingPlus()
    {
        var rows = ItemTransactionRules.Build(
        [
            Line("TR", 7, qty: 4, warehouse: "MAIN", outbound: true),
            Line("TR", 7, qty: 4, warehouse: "SUB", outbound: false),
        ]);

        rows.Select(r => (r.WarehouseCode, r.Qty)).Should().Equal(("MAIN", -4m), ("SUB", 4m));
    }

    [Fact, Trait("Id", "MM-UC-025-T02"), Trait("Id", "MM-UT-819"), Trait("Rule", "MM-BR-819")]
    public void ShipmentAndItsInvoice_AreTwoRows_BothMinus_WithPositiveAmounts()
    {
        var rows = ItemTransactionRules.Build(
        [
            Line("SH", 1, qty: 3, amount: null, price: 10m, dcRate: -10m),
            Line("IV", 2, qty: 3, amount: 27m),
            Line("CM", 3, qty: -1, amount: -9m),
        ]);

        rows.Select(r => (r.Type, r.Qty, r.Amount)).Should().Equal(("SH", -3m, 27m), ("IV", -3m, 27m), ("CM", 1m, 9m));
    }

    [Fact, Trait("Id", "MM-UC-025-T06"), Trait("Id", "MM-UT-819"), Trait("Rule", "MM-BR-819")]
    public void ADocument_IsOneRow_WithTheSumOfTheItemsLines()
    {
        var rows = ItemTransactionRules.Build(
        [
            Line("PO", 1, qty: 2, amount: 20m),
            Line("PO", 1, qty: 3, amount: 30m),
            Line("PO", 2, qty: 1, amount: 10m),
        ]);

        rows.Select(r => (r.DocId, r.Qty, r.Amount)).Should().BeEquivalentTo([(1L, 5m, 50m), (2L, 1m, 10m)]);
    }

    [Fact, Trait("Id", "MM-UC-025-T07"), Trait("Id", "MM-UT-819"), Trait("Rule", "MM-BR-819")]
    public void Rows_AreNewestFirst_ThenByType()
    {
        var rows = ItemTransactionRules.Build(
        [
            Line("GR", 1, day: Day.AddDays(-2)),
            Line("IV", 2, day: Day),
            Line("PO", 3, day: Day.AddDays(-5)),
            Line("SO", 4, day: Day),
        ]);

        rows.Select(r => r.DocId).Should().Equal(4, 2, 1, 3);
    }

    [Fact, Trait("Id", "MM-UT-819"), Trait("Rule", "MM-BR-819")]
    public void Period_DefaultsToTheLast120DaysUpToToday()
    {
        ItemTransactionRules.PeriodOf(null, null, Day).Should().Be(new ItemTransactionPeriod(Day.AddDays(-120), Day));
        ItemTransactionRules.PeriodOf(null, Day.AddDays(-1), Day).Should().Be(new ItemTransactionPeriod(Day.AddDays(-121), Day.AddDays(-1)));
        ItemTransactionRules.PeriodOf(Day.AddDays(-3), null, Day).Should().Be(new ItemTransactionPeriod(Day.AddDays(-3), Day));
    }

    private static ItemTransactionLine Line(
        string type, long docId, decimal qty = 1m, decimal? amount = 1m, DateOnly? day = null, string? warehouse = null,
        bool outbound = false, decimal price = 0m, decimal dcRate = 0m) =>
        new(type, docId, type + docId, day ?? Day, null, warehouse, null, qty, amount, outbound, price, dcRate);
}
