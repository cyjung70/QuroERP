using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.OnHand;

namespace QuroErp.Api.Tests.Mm.OnHand;

/// <summary>
/// GET /api/mm/onhand (TASK-CORE-142, mcp-server.md "stock_on_hand"): the on hand by item, warehouse, Location and Lot of the
/// signed-in company, without zero keys, and the inventory statement screen permission. The SQL is covered on real PostgreSQL by
/// OnHandRepositoryTests.
/// </summary>
public class OnHandApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Route = OnHandRoutes.Base;

    [Fact, Trait("Id", "CORE-142-IT-01")]
    public async Task OneItem_InTwoWarehouses_GivesARowPerWarehouse_WithItsColumns()
    {
        var client = await factory.AdminAsync();

        var list = await client.GetFromJsonAsync<OnHandListDto>($"{Route}?itemId=1");

        list!.Total.Should().Be(2);
        list.Items.Should().Equal(
            new OnHandRowDto(1, "BOLT", "Hex Bolt", "EA", 2, "CONSIGN", "Consignment", 20, "*", 10, "*", null, 4m),
            new OnHandRowDto(1, "BOLT", "Hex Bolt", "EA", 1, "MAIN", "Main", 10, "*", 10, "*", null, 12m));
    }

    [Fact, Trait("Id", "CORE-142-IT-02")]
    public async Task LotManagedItem_GivesARowPerLot_WithTheExpiryDate()
    {
        var client = await factory.AdminAsync();

        var list = await client.GetFromJsonAsync<OnHandListDto>($"{Route}?itemId=2&warehouseId=1");

        list!.Items.Select(r => (r.LotNo, r.ExpiryDt, r.OnHandQty)).Should().Equal(
            ("L1", (DateOnly?)new DateOnly(2027, 2, 1), 5m), ("L2", (DateOnly?)new DateOnly(2027, 3, 1), 3m));
    }

    [Fact, Trait("Id", "CORE-142-IT-03")]
    public async Task ZeroKeys_AreLeftOut_AndPagesAreCounted()
    {
        var client = await factory.AdminAsync();

        var all = await client.GetFromJsonAsync<OnHandListDto>(Route);
        var second = await client.GetFromJsonAsync<OnHandListDto>($"{Route}?page=2&size=3");

        all!.Total.Should().Be(4);
        all.Items.Should().NotContain(r => r.OnHandQty == 0m);
        all.Items.Should().NotContain(r => r.LocationCode == "A-01");
        second!.Total.Should().Be(4);
        second.Items.Select(r => r.LotNo).Should().Equal("L2");
    }

    [Fact, Trait("Id", "CORE-142-IT-04")]
    public async Task AnotherCompanysItemId_GivesAnEmptyList()
    {
        var client = await factory.AdminAsync();

        var list = await client.GetFromJsonAsync<OnHandListDto>($"{Route}?itemId=99");

        list!.Items.Should().BeEmpty();
        list.Total.Should().Be(0);
    }

    [Fact, Trait("Id", "CORE-142-IT-05"), Trait("Id", "BC-UT-214")]
    public async Task WithoutTheInventoryStatementScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        using var response = await factory.NonAdmin().GetAsync(Route);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-007");
        (await factory.CreateClient().GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
