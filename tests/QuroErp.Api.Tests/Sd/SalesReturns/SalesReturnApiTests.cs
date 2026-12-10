using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Sd.SalesReturns;

namespace QuroErp.Api.Tests.Sd.SalesReturns;

/// <summary>
/// /api/sd/sales-returns access (SD-UC-052, BC-BR-214). The rules and the database behaviour are covered by the Domain tests and
/// the SalesReturnServiceTests on real PostgreSQL; these check that every change needs Full Access before anything is read.
/// </summary>
public class SalesReturnApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly SaveSalesReturnRequest Return = new(1, new DateOnly(2026, 11, 20), null, null, [new(1, null, 1m)]);

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Changes_WithoutFullAccess_Return403()
    {
        var client = factory.NonAdmin();

        var responses = new[]
        {
            await client.PostAsJsonAsync(SalesReturnRoutes.Base, Return),
            await client.PostAsJsonAsync(
                $"{SalesReturnRoutes.Base}/1/{SalesReturnRoutes.Void}",
                new VoidSalesReturnRequest(DateTimeOffset.Parse("2026-11-04T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture))),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Reads_WithoutTheScreen_Return403_AndWithoutSignIn_Return401()
    {
        var client = factory.NonAdmin();

        (await client.GetAsync(SalesReturnRoutes.Base)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{SalesReturnRoutes.Base}/1")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{SalesReturnRoutes.Base}/{SalesReturnRoutes.ReturnableLines}?shipmentId=1")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient().GetAsync(SalesReturnRoutes.Base)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
