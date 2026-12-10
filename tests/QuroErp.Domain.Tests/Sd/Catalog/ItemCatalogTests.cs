using FluentAssertions;
using QuroErp.Domain.Sd.Catalog;

namespace QuroErp.Domain.Tests.Sd.Catalog;

/// <summary>Item catalog rules (SD-UC-028): conditions, cards per item group, their order, pages and the card item.</summary>
public class ItemCatalogTests
{
    private static ItemCatalogItem Item(
        string itemCd, string? group = null, string? itemClass = "BOLT", string? plating = "R", string? validFlag = "Y",
        bool hasImage = false, long? altGroupId = null, decimal onhand = 0m) =>
        new(itemCd.GetHashCode(), group ?? itemCd, itemCd, itemCd + " NAME", itemClass, plating, validFlag, 10m, onhand, hasImage, altGroupId);

    [Theory, Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    [InlineData(null, "Y")]
    [InlineData("", "Y")]
    [InlineData(" y ", "Y")]
    [InlineData("n", "N")]
    [InlineData("ALL", null)]
    public void Filter_UseFlag_IsYByDefault_AndAllIsEveryItem(string? given, string? expected)
    {
        ItemCatalog.Filter(null, null, null, given).ValidFlag.Should().Be(expected);
    }

    [Fact, Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    public void Filter_TrimsAndUpperCasesText_AndBlankIsNoCondition()
    {
        ItemCatalog.Filter(" bo ", "ab-1", " nut ", null).Should().Be(new ItemCatalogFilter("BO", "AB-1", "NUT", "Y"));
        ItemCatalog.Filter(" ", "", null, "Y").Should().Be(new ItemCatalogFilter(null, null, null, "Y"));
    }

    [Fact, Trait("Id", "SD-UC-028-T01"), Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    public void Cards_OnePerItemGroup_ByItemClassNoneFirst_ThenItemGroup()
    {
        var cards = ItemCatalog.Cards(
        [
            Item("B2", itemClass: "NUT"), Item("A1G", group: "A1", plating: "G", itemClass: "NUT"), Item("A1", itemClass: "NUT"),
            Item("C3", itemClass: "BOLT"), Item("D4", itemClass: null),
        ]);

        cards.Select(c => (c.ItemGroupCd, c.ItemClass)).Should().Equal(("D4", null), ("C3", "BOLT"), ("A1", "NUT"), ("B2", "NUT"));
    }

    [Fact, Trait("Id", "SD-UC-028-T01"), Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    public void Pages_Have18Cards_AndAreNamedByTheirFirstAndLastGroup()
    {
        var cards = ItemCatalog.Cards(Enumerable.Range(1, 40).Select(i => Item($"G{i:D2}")));

        var pages = ItemCatalog.Pages(cards);

        pages.Should().Equal(
            new ItemCatalogPageRange(1, "G01", "G18"), new ItemCatalogPageRange(2, "G19", "G36"), new ItemCatalogPageRange(3, "G37", "G40"));
        ItemCatalog.Page(cards, 1).Select(c => c.ItemGroupCd).Should().HaveCount(18).And.StartWith("G01").And.EndWith("G18");
        ItemCatalog.Page(cards, 3).Select(c => c.ItemGroupCd).Should().Equal("G37", "G38", "G39", "G40");
        ItemCatalog.Page(cards, 4).Should().BeEmpty();
        ItemCatalog.Pages([]).Should().BeEmpty();
    }

    [Theory, Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    [InlineData(null, 1)]
    [InlineData(0, 1)]
    [InlineData(-3, 1)]
    [InlineData(2, 2)]
    public void PageOf_StartsAt1(int? given, int expected)
    {
        ItemCatalog.PageOf(given).Should().Be(expected);
    }

    [Fact, Trait("Id", "SD-UC-028-T02"), Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    public void Card_ShowsEveryItemOfTheGroup_ByItemCode()
    {
        var card = ItemCatalog.Cards(
        [
            Item("A1S", group: "A1", plating: "S"), Item("A1G", group: "A1", plating: "G"), Item("A1", onhand: 5m),
            Item("A1B", group: "A1", plating: "B", validFlag: "N"),
        ]).Single();

        card.Items.Select(i => i.ItemCd).Should().Equal("A1", "A1B", "A1G", "A1S");
        card.Items[0].OnhandQty.Should().Be(5m);
    }

    [Fact, Trait("Id", "SD-UC-028-T03"), Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    public void ItemNotInUse_IsShownRed_AndOnlyNIsNotInUse()
    {
        ItemCatalog.IsNotInUse(Item("A", validFlag: "N")).Should().BeTrue();
        ItemCatalog.IsNotInUse(Item("A", validFlag: "Y")).Should().BeFalse();
        ItemCatalog.IsNotInUse(Item("A", validFlag: null)).Should().BeFalse();
    }

    [Fact, Trait("Id", "SD-UC-028-T04"), Trait("Id", "SD-UT-607"), Trait("Rule", "SD-BR-607")]
    public void CardItem_IsPlatingROrEmptyFirst_ThenByItemCode()
    {
        var order = ItemCatalog.CardOrder(
        [
            Item("A1G", group: "A1", plating: "G", itemClass: "GOLD"), Item("A1E", group: "A1", plating: null, itemClass: "PLAIN"),
            Item("A1", plating: "R", itemClass: "BOLT"), Item("A1B", group: "A1", plating: "B"),
        ]);

        order.Select(i => i.ItemCd).Should().Equal("A1", "A1E", "A1B", "A1G");
    }

    [Fact, Trait("Id", "SD-UC-028-T04"), Trait("Id", "SD-UT-607"), Trait("Rule", "SD-BR-607")]
    public void Card_TakesItemClassFromTheCardItem_HasAnImageWhenAnyItemHasOne_AndTheFirstAlternateGroup()
    {
        var withR = ItemCatalog.Cards(
        [
            Item("A1G", group: "A1", plating: "G", itemClass: "GOLD", hasImage: true, altGroupId: 7),
            Item("A1", itemClass: "BOLT"),
        ]).Single();
        var withoutR = ItemCatalog.Cards([Item("B1G", group: "B1", plating: "G", itemClass: "GOLD")]).Single();

        (withR.ItemClass, withR.HasImage, withR.AlternateItemGroupId).Should().Be(("BOLT", true, 7L));
        (withoutR.ItemGroupCd, withoutR.ItemClass, withoutR.HasImage, withoutR.AlternateItemGroupId).Should().Be(("B1", "GOLD", false, (long?)null));
    }

    [Fact, Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-602")]
    public void CartItem_IsAnItemInUse_WithPlatingROrEmpty()
    {
        ItemCatalog.CartItem([Item("A1G", group: "A1", plating: "G"), Item("A1")])!.ItemCd.Should().Be("A1");
        ItemCatalog.CartItem([Item("A1G", group: "A1", plating: "G"), Item("A1E", group: "A1", plating: " ")])!.ItemCd.Should().Be("A1E");
        ItemCatalog.CartItem([Item("A1G", group: "A1", plating: "G"), Item("A1", validFlag: "N")]).Should().BeNull();
        ItemCatalog.CartItem([Item("A1G", group: "A1", plating: "G")]).Should().BeNull();
    }

    [Fact, Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-602")]
    public void Card_WithoutACartItem_TurnsAddToCartOff()
    {
        var cards = ItemCatalog.Cards([Item("A1"), Item("B1G", group: "B1", plating: "G"), Item("C1", validFlag: "N")]);

        cards.Select(c => (c.ItemGroupCd, c.CartItemCd)).Should().Equal(("A1", "A1"), ("B1", null), ("C1", null));
    }
}
