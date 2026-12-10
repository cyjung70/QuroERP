using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.VendorReturns;

namespace QuroErp.Api.Tests.Mm.VendorReturns;

/// <summary>
/// /api/mm/vendor-returns access (MM-UC-033, BC-BR-214). The rules and the database behaviour are covered by the Domain tests and
/// the VendorReturnServiceTests on real PostgreSQL; these check that every change needs Full Access before anything is read.
/// </summary>
public class VendorReturnApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly SaveVendorReturnRequest Return = new(1, new DateOnly(2026, 11, 20), null, [new(1, null, 1m)]);

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Changes_WithoutFullAccess_Return403()
    {
        var client = factory.NonAdmin();

        var responses = new[]
        {
            await client.PostAsJsonAsync(VendorReturnRoutes.Base, Return),
            await client.PostAsJsonAsync(
                $"{VendorReturnRoutes.Base}/1/{VendorReturnRoutes.Void}", new VoidVendorReturnRequest(DateTimeOffset.Parse("2026-11-04T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture))),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Reads_WithoutTheScreen_Return403_AndWithoutSignIn_Return401()
    {
        var client = factory.NonAdmin();

        (await client.GetAsync(VendorReturnRoutes.Base)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{VendorReturnRoutes.Base}/1")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{VendorReturnRoutes.Base}/{VendorReturnRoutes.ReturnableLines}?goodsReceiptId=1")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient().GetAsync(VendorReturnRoutes.Base)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
