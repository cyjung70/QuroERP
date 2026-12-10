using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Sd.Catalog;
using QuroErp.Domain.Sd.Catalog;

namespace QuroErp.Api.Tests.Sd.Catalog;

/// <summary>
/// /api/sd/item-catalog (TASK-SD-033, SD-UC-028): one page of item group cards and the page list, and the screen permission
/// (BC-BR-214). The rules are covered by ItemCatalogTests and the SQL by ItemCatalogRepositoryTests on real PostgreSQL. Each test
/// uses its own host.
/// </summary>
public class ItemCatalogApiTests
{
    private const string Base = ItemCatalogRoutes.Base;

    private static ItemCatalogItem Item(long id, string itemCd, string? group = null, string? plating = "R", string validFlag = "Y") =>
        new(id, group ?? itemCd, itemCd, itemCd + " NAME", "BOLT", plating, validFlag, 12.5m, 3m, false, null);

    [Fact, Trait("Id", "SD-UC-028-T01"), Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    public async Task Get_Gives18CardsAPage_AndThePageList()
    {
        await using var factory = new ApiFactory();
        factory.ItemCatalog.Add([.. Enumerable.Range(1, 20).Select(i => Item(i, $"G{i:D2}"))]);
        var client = await factory.AdminAsync();

        var first = await client.GetFromJsonAsync<ItemCatalogPageDto>(Base);
        var second = await client.GetFromJsonAsync<ItemCatalogPageDto>(Base + "?page=2");

        first!.Cards.Should().HaveCount(ItemCatalog.PageSize);
        (first.Page, first.PageSize, first.TotalCount).Should().Be((1, 18, 20));
        first.Pages.Should().Equal(new ItemCatalogPageRangeDto(1, "G01", "G18"), new ItemCatalogPageRangeDto(2, "G19", "G20"));
        second!.Cards.Select(c => c.ItemGroupCd).Should().Equal("G19", "G20");
        second.Page.Should().Be(2);
    }

    [Fact, Trait("Id", "SD-UC-028-T02"), Trait("Id", "SD-UC-028-T03"), Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-606")]
    public async Task Get_CardShowsEveryItemOfTheGroup_NotInUseMarked_AndTheCartItem()
    {
        await using var factory = new ApiFactory();
        factory.ItemCatalog.Add(Item(1, "A1G", group: "A1", plating: "G"), Item(2, "A1"), Item(3, "A1S", group: "A1", plating: "S", validFlag: "N"));
        var client = await factory.AdminAsync();

        var page = await client.GetFromJsonAsync<ItemCatalogPageDto>(Base);

        var card = page!.Cards.Should().ContainSingle().Subject;
        (card.ItemGroupCd, card.ItemClass, card.HasImage, card.CartItemCd).Should().Be(("A1", "BOLT", false, "A1"));
        card.Items.Select(i => (i.ItemCd, i.SoUsdPrc, i.OnhandQty, i.NotInUse))
            .Should().Equal(("A1", (decimal?)12.5m, 3m, false), ("A1G", 12.5m, 3m, false), ("A1S", 12.5m, 3m, true));
    }

    [Fact, Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    public async Task Get_PassesTheConditions_UpperCase_WithUseFlagYByDefault()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        await client.GetFromJsonAsync<ItemCatalogPageDto>(Base + "?itemClass=bo&itemCd=a1&itemNm=hex");
        var defaults = factory.ItemCatalog.LastFilter;
        await client.GetFromJsonAsync<ItemCatalogPageDto>(Base + "?cvalidFlag=ALL");
        var all = factory.ItemCatalog.LastFilter;

        defaults.Should().Be(new ItemCatalogFilter("BO", "A1", "HEX", "Y"));
        all.Should().Be(new ItemCatalogFilter(null, null, null, null));
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public async Task Get_WithoutTheCatalogMenu_Returns403_AndWithoutSignIn401()
    {
        await using var factory = new ApiFactory();

        (await factory.NonAdmin().GetAsync(Base)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient().GetAsync(Base)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
