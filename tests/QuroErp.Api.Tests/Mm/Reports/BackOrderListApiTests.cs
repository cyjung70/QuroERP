using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/back-order-list (TASK-MM-013, MM-UC-007): the screen permission, the rows, the receipt number condition and its
/// order screen link. The rules are covered by BackOrderListTests and on real PostgreSQL by BackOrderListRepositoryTests.
/// </summary>
public class BackOrderListApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string List = BackOrderListRoutes.List;

    private InMemoryBackOrderListRepository Repository =>
        (InMemoryBackOrderListRepository)factory.Services.GetRequiredService<IBackOrderListRepository>();

    [Fact, Trait("Id", "MM-UT-151"), Trait("Rule", "MM-BR-151")]
    public async Task List_ReturnsTheOpenOrdersOfTheReceivedInventoryItems()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<BackOrderRowDto>>($"{List}?grNo={InMemoryBackOrderListRepository.GrNo}");

        // The closed order and the service item are left out
        rows!.Select(r => (r.ItemCd, r.ItemName, r.GrQty, r.CustomerId, r.CName, r.SalesOrderId, r.SoNo, r.SoDt, r.BoQty))
            .Should().Equal(("BOLT", "Hex Bolt", 10m, 10L, "ALPHA TRADING", 101L, "SO0000001", (DateOnly?)new DateOnly(2026, 12, 1), 6m));
    }

    [Fact, Trait("Id", "MM-UC-007-T03")]
    public async Task List_ReadsTheReceiptNumberInUpperCase_AndAnUnknownReceiptIsEmpty()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<BackOrderRowDto>>($"{List}?grNo=%20gr0000001%20");
        Repository.LastGrNo.Should().Be("GR0000001");
        var none = await client.GetFromJsonAsync<List<BackOrderRowDto>>($"{List}?grNo=GR9999999");

        rows.Should().ContainSingle();
        none.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UC-007-T03")]
    public async Task List_WithoutAReceiptNumber_Returns400()
    {
        var client = await factory.AdminAsync();

        using var response = await client.GetAsync(List);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("Common-E-005");
        problem.GetProperty("args")[0].GetString().Should().Be("grNo");
    }

    [Fact, Trait("Id", "MM-UT-152"), Trait("Rule", "MM-BR-152")]
    public async Task EachRow_HasTheAddressOfItsSalesOrderScreen()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<BackOrderRowDto>>($"{List}?grNo={InMemoryBackOrderListRepository.GrNo}");

        rows!.Single().SalesOrderPath.Should().Be("/sd/sales-order/SO0000001");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var path = $"{List}?grNo={InMemoryBackOrderListRepository.GrNo}";

        (await factory.NonAdmin().GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient().GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
