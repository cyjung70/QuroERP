using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Application.Bc.Roles;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Domain.Common.Auth;
using static QuroErp.Api.Tests.Bc.Items.InMemoryAlternateItemListRepository;

namespace QuroErp.Api.Tests.Bc.Items;

/// <summary>
/// /api/bc/alternate-item-groups/{id}/item-groups (BC-UC-021, SD-BR-608, SD-BR-602, BC-BR-214). The API key role (manager) gets the
/// item catalog menu on its own host; the shared host leaves it without the menu.
/// </summary>
public class AlternateItemListApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "BC-UC-021-T01"), Trait("Id", "BC-UC-021-T02"), Trait("Rule", "SD-BR-608")]
    public async Task Get_WithTheCatalogMenu_ReturnsTheOtherItemGroupsWithRAndGPriceAndStock()
    {
        await using var granted = CatalogGranted();

        var rows = await granted.NonAdmin().GetFromJsonAsync<List<AlternateItemListRowDto>>(AlternateItemListRoutes.For(BoltId, " b100 "));

        rows!.Should().Equal(
            new AlternateItemListRowDto("B200", "PART", null, null, null, "B200G", 15m, 1m, false),
            new AlternateItemListRowDto("B300", "PART", "B300", 9m, 0m, null, null, null, false));
    }

    [Fact, Trait("Id", "BC-UC-021-T03"), Trait("Rule", "SD-BR-602")]
    public async Task Get_WithoutExclusion_MarksOnlyTheGroupWithAnActiveRItemAsOpeningTheCart()
    {
        await using var granted = CatalogGranted();

        var rows = await granted.NonAdmin().GetFromJsonAsync<List<AlternateItemListRowDto>>(AlternateItemListRoutes.For(BoltId));

        rows!.Select(r => (r.ItemGroupCd, r.CanAddToCart)).Should().Equal(("B100", true), ("B200", false), ("B300", false));
        rows![0].Should().Be(new AlternateItemListRowDto("B100", "PART", "B100", 10m, 7.5m, "B100G", 12m, 3m, true));
    }

    [Fact, Trait("Id", "BC-UC-021"), Trait("Rule", "SD-BR-608")]
    public async Task Get_AGroupWithoutOtherItemGroups_ReturnsAnEmptyList()
    {
        await using var granted = CatalogGranted();

        var empty = await granted.NonAdmin().GetFromJsonAsync<List<AlternateItemListRowDto>>(AlternateItemListRoutes.For(NutId));

        empty.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-021-T04"), Trait("Rule", "SD-BR-608")]
    public async Task Get_AnUnknownGroup_OrAnotherCompanysGroup_Is404CommonE006()
    {
        await using var granted = CatalogGranted();
        var admin = await granted.AdminAsync();

        using var unknown = await granted.NonAdmin().GetAsync(AlternateItemListRoutes.For(999));
        using var otherCompanys = await admin.GetAsync(AlternateItemListRoutes.For(BoltId));
        using var own = await admin.GetAsync(AlternateItemListRoutes.For(AdminCompanyGroupId));

        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await unknown.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-006");
        otherCompanys.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await otherCompanys.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-006");
        own.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact, Trait("Id", "BC-UC-021-T05"), Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public async Task Get_WithoutTheCatalogMenu_Is403CommonE007_AndWithoutToken_401()
    {
        using var forbidden = await factory.NonAdmin().GetAsync(AlternateItemListRoutes.For(BoltId));
        using var anonymous = await factory.CreateClient().GetAsync(AlternateItemListRoutes.For(BoltId));

        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await forbidden.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-007");
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // A fresh host whose API key role (manager) has the item catalog menu, read only
    private static ApiFactory CatalogGranted()
    {
        var fresh = new ApiFactory();
        fresh.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.ItemCatalog, false)));
        return fresh;
    }
}
