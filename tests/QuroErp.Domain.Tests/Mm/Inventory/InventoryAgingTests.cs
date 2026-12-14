using FluentAssertions;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Domain.Tests.Mm.Inventory;

/// <summary>Inventory aging rules MM-BR-655, MM-BR-656 (MM-UC-012, MM-UC-013).</summary>
public class InventoryAgingTests
{
    private static readonly DateOnly Day = new(2026, 11, 20);

    [Theory, Trait("Id", "MM-UT-655"), Trait("Rule", "MM-BR-655")]
    // Elapsed 0 or less is term 1
    [InlineData(0, 1)]
    [InlineData(-3, 1)]
    [InlineData(1, 1)]
    [InlineData(15, 1)]
    [InlineData(16, 2)]
    [InlineData(30, 2)]
    [InlineData(31, 3)]
    [InlineData(60, 4)]
    [InlineData(61, 5)]
    [InlineData(75, 5)]
    // Over 5N is term 6
    [InlineData(76, 6)]
    [InlineData(400, 6)]
    public void TermOf_PutsTheElapsedDaysInTermsOfNDays(int elapsed, int term) =>
        InventoryAgingRules.TermOf(Day, Day.AddDays(-elapsed), 15).Should().Be(term);

    [Fact, Trait("Id", "MM-UT-655"), Trait("Rule", "MM-BR-655")]
    public void TermOf_NoDelivery_IsTerm6() => InventoryAgingRules.TermOf(Day, null, 15).Should().Be(6);

    [Fact, Trait("Id", "MM-UT-655"), Trait("Rule", "MM-BR-655")]
    public void TermOf_LargeTermDays_DoNotOverflow() =>
        InventoryAgingRules.TermOf(Day, DateOnly.MinValue, int.MaxValue).Should().Be(1);

    [Fact, Trait("Id", "MM-UT-655"), Trait("Rule", "MM-BR-655")]
    public void Build_Summary_AddsTheItemsOfAClassInTheirTerms_ByClass_WithoutZeroRows()
    {
        InventoryAgingItem[] items =
        [
            new(1, "BOLT", "Bolt", "HW", 10m, Day.AddDays(-3)),
            new(2, "NUT", "Nut", "HW", 4m, Day.AddDays(-20)),
            new(3, "SCREW", "Screw", "HW", 2m, null),
            new(4, "WIRE", "Wire", "CB", 7m, Day.AddDays(-50)),
            new(5, "EMPTY", "Empty", "ZZ", 0m, Day),
        ];

        var rows = InventoryAgingRules.Build(items, Day, 15, detail: false);

        rows.Select(r => (r.ItemClass, r.ItemId, r.Term1Qty, r.Term2Qty, r.Term3Qty, r.Term4Qty, r.Term5Qty, r.Term6Qty)).Should().Equal(
            ("CB", (long?)null, 0m, 0m, 0m, 7m, 0m, 0m),
            ("HW", (long?)null, 10m, 4m, 0m, 0m, 0m, 2m));
    }

    [Fact, Trait("Id", "MM-UT-656"), Trait("Rule", "MM-BR-656")]
    public void Build_Detail_GivesOneRowPerItem_ByItemCode_WithTheSameTerms()
    {
        InventoryAgingItem[] items =
        [
            new(2, "NUT", "Nut", "HW", 4m, Day.AddDays(-20)),
            new(1, "BOLT", "Bolt", "HW", 10m, Day.AddDays(-3)),
            new(3, "SCREW", "Screw", "HW", 0m, null),
        ];

        var rows = InventoryAgingRules.Build(items, Day, 15, detail: true);

        rows.Select(r => (r.ItemCd, r.Term1Qty, r.Term2Qty)).Should().Equal(("BOLT", 10m, 0m), ("NUT", 0m, 4m));
    }

    [Fact, Trait("Id", "MM-UT-659"), Trait("Rule", "MM-BR-659")]
    public void Build_TheTermsOfARow_AddUpToItsBalance_EvenWhenNegative()
    {
        InventoryAgingItem[] items = [new(1, "BOLT", "Bolt", "HW", -3m, Day.AddDays(-100))];

        var row = InventoryAgingRules.Build(items, Day, 15, detail: true).Single();

        row.Terms.Sum().Should().Be(-3m);
        row.Term6Qty.Should().Be(-3m);
    }
}
