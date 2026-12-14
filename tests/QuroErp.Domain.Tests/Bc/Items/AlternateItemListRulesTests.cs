using FluentAssertions;
using QuroErp.Domain.Bc.Items;

namespace QuroErp.Domain.Tests.Bc.Items;

/// <summary>The alternate item list (BC-UC-021, SD-BR-608, SD-BR-602).</summary>
public class AlternateItemListRulesTests
{
    private static AlternateListItem Item(
        string group, string code, string? plating, decimal? price = 1m, decimal stock = 0m, string? itemClass = "PART", string? valid = "Y") =>
        new(group, code, itemClass, plating, valid, price, stock);

    [Fact, Trait("Id", "SD-UT-608"), Trait("Id", "BC-UC-021-T01"), Trait("Rule", "SD-BR-608")]
    public void Build_LeavesOutTheCurrentItemGroup_AndOrdersByItemClassThenItemGroup()
    {
        var rows = AlternateItemListRules.Build(
            [Item("C1", "C1", "R", itemClass: "TOOL"), Item("A1", "A1", "R"), Item("B1", "B1", "R"), Item("A0", "A0", "R", itemClass: "TOOL")],
            "B1");

        rows.Select(r => (r.ItemClass, r.ItemGroupCd)).Should().Equal(("PART", "A1"), ("TOOL", "A0"), ("TOOL", "C1"));
    }

    [Fact, Trait("Id", "SD-UT-608"), Trait("Id", "BC-UC-021-T02"), Trait("Rule", "SD-BR-608")]
    public void Build_PutsThePlatingRAndGItemsPriceAndStockInTheirColumns()
    {
        var rows = AlternateItemListRules.Build(
            [Item("A1", "A1G", "G", 12m, 3m), Item("A1", "A1", "R", 10m, 7.5m), Item("B1", "B1G", "G", null, 0m), Item("C1", "C1", null, 5m, 2m)],
            null);

        rows.Should().Equal(
            new AlternateItemListRow("A1", "PART", new("A1", 10m, 7.5m), new("A1G", 12m, 3m), true),
            new AlternateItemListRow("B1", "PART", null, new("B1G", null, 0m), false),
            new AlternateItemListRow("C1", "PART", new("C1", 5m, 2m), null, true));
    }

    [Fact, Trait("Id", "SD-UT-608"), Trait("Rule", "SD-BR-608")]
    public void Build_WithNoOtherItemGroups_IsEmpty()
    {
        AlternateItemListRules.Build([Item("A1", "A1", "R"), Item("A1", "A1G", "G")], "A1").Should().BeEmpty();
        AlternateItemListRules.Build([], null).Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-602"), Trait("Id", "BC-UC-021-T03"), Trait("Rule", "SD-BR-602")]
    public void Build_OpensTheCart_OnlyForAnActiveItemWithPlatingROrEmpty()
    {
        var rows = AlternateItemListRules.Build(
            [
                Item("A1", "A1", "R"),
                Item("B1", "B1", "", valid: null),
                Item("C1", "C1", "R", valid: "N"),
                Item("D1", "D1G", "G"),
            ],
            null);

        rows.Select(r => (r.ItemGroupCd, r.CanAddToCart)).Should().Equal(("A1", true), ("B1", true), ("C1", false), ("D1", false));
    }
}
