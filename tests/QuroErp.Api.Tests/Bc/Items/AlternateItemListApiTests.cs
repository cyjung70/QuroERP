using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Bc.Items;
using static QuroErp.Api.Tests.Bc.Items.InMemoryAlternateItemListRepository;

namespace QuroErp.Api.Tests.Bc.Items;

/// <summary>/api/bc/alternate-item-groups/{id}/item-groups (BC-UC-021, SD-BR-608, SD-BR-602).</summary>
public class AlternateItemListApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "BC-UC-021-T01"), Trait("Id", "BC-UC-021-T02"), Trait("Rule", "SD-BR-608")]
    public async Task Get_ForAnySignedInCaller_ReturnsTheOtherItemGroupsWithRAndGPriceAndStock()
    {
        var rows = await factory.NonAdmin().GetFromJsonAsync<List<AlternateItemListRowDto>>(AlternateItemListRoutes.For(BoltId, " b100 "));

        rows!.Should().Equal(
            new AlternateItemListRowDto("B200", "PART", null, null, null, "B200G", 15m, 1m, false),
            new AlternateItemListRowDto("B300", "PART", "B300", 9m, 0m, null, null, null, false));
    }

    [Fact, Trait("Id", "BC-UC-021-T03"), Trait("Rule", "SD-BR-602")]
    public async Task Get_WithoutExclusion_MarksOnlyTheGroupWithAnActiveRItemAsOpeningTheCart()
    {
        var rows = await factory.NonAdmin().GetFromJsonAsync<List<AlternateItemListRowDto>>(AlternateItemListRoutes.For(BoltId));

        rows!.Select(r => (r.ItemGroupCd, r.CanAddToCart)).Should().Equal(("B100", true), ("B200", false), ("B300", false));
        rows![0].Should().Be(new AlternateItemListRowDto("B100", "PART", "B100", 10m, 7.5m, "B100G", 12m, 3m, true));
    }

    [Fact, Trait("Id", "BC-UC-021")]
    public async Task Get_AGroupWithoutItems_ReturnsAnEmptyList_AndWithoutToken_401()
    {
        var empty = await factory.NonAdmin().GetFromJsonAsync<List<AlternateItemListRowDto>>(AlternateItemListRoutes.For(999));
        using var anonymous = await factory.CreateClient().GetAsync(AlternateItemListRoutes.For(BoltId));

        empty.Should().BeEmpty();
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
