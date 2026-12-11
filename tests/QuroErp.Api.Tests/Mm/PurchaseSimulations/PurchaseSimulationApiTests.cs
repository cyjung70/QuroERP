using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.PurchaseSimulations;

namespace QuroErp.Api.Tests.Mm.PurchaseSimulations;

/// <summary>
/// /api/mm/purchase-simulations access (MM-UC-002, BC-BR-214). The rules and the database behaviour are covered by the Domain tests
/// and the PurchaseSimulationServiceTests on real PostgreSQL; these check that every change needs Full Access before anything is
/// read, and reading needs a sign-in and the screen.
/// </summary>
public class PurchaseSimulationApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly SavePurchaseSimulationRequest Save = new(null, null, [new(1, null)]);
    private static readonly UpdatePurchaseSimulationRequest Update = new(null, [], DateTimeOffset.UnixEpoch);
    private static readonly CreateSimulationPurchaseOrderRequest Order = new(1, [new(1, 1m)]);

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Changes_WithoutFullAccess_Return403()
    {
        var client = factory.NonAdmin();

        var responses = new[]
        {
            await client.PostAsJsonAsync(PurchaseSimulationRoutes.Base, Save),
            await client.PutAsJsonAsync($"{PurchaseSimulationRoutes.Base}/1", Update),
            await client.DeleteAsync($"{PurchaseSimulationRoutes.Base}/1?updatedAt=2026-12-08T00:00:00Z"),
            await client.PostAsJsonAsync($"{PurchaseSimulationRoutes.Base}/{PurchaseSimulationRoutes.PurchaseOrders}", Order),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Reads_WithoutTheScreen_Return403_AndWithoutSignIn_Return401()
    {
        string[] reads =
        [
            $"{PurchaseSimulationRoutes.Base}/{PurchaseSimulationRoutes.Sources}",
            $"{PurchaseSimulationRoutes.Base}/{PurchaseSimulationRoutes.SourcesXlsx}",
            PurchaseSimulationRoutes.Base,
            $"{PurchaseSimulationRoutes.Base}/1",
        ];
        var client = factory.NonAdmin();
        var anonymous = factory.CreateClient();

        foreach (var url in reads)
        {
            (await client.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Forbidden, url);
            (await anonymous.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, url);
        }
    }
}
