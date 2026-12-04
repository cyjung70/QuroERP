using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Sd.ArReceipts;

namespace QuroErp.Api.Tests.Sd.ArReceipts;

/// <summary>
/// /api/sd/ar-receipts access (SD-UC-029, BC-BR-214). The rules and the database behaviour are covered by the Domain tests and the
/// ArReceiptServiceTests on real PostgreSQL; these check that every change needs Full Access before anything is read.
/// </summary>
public class ArReceiptApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly SaveArReceiptRequest Receipt = new(1, new DateOnly(2026, 12, 4), "CHECK", null, null, null, 10m, null, [], null);

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Changes_WithoutFullAccess_Return403()
    {
        var client = factory.NonAdmin();

        var responses = new[]
        {
            await client.PostAsJsonAsync(ArReceiptRoutes.Base, Receipt),
            await client.PutAsJsonAsync($"{ArReceiptRoutes.Base}/1", Receipt),
            await client.DeleteAsync($"{ArReceiptRoutes.Base}/1?updatedAt=2026-12-04T00:00:00Z"),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Reads_WithoutTheScreen_Return403_AndWithoutSignIn_Return401()
    {
        var client = factory.NonAdmin();

        (await client.GetAsync(ArReceiptRoutes.Base)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{ArReceiptRoutes.Base}/1")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{ArReceiptRoutes.Base}/{ArReceiptRoutes.OpenInvoices}?customerId=1")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient().GetAsync(ArReceiptRoutes.Base)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
