using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Sd.Quotations;

namespace QuroErp.Api.Tests.Sd.Quotations;

/// <summary>
/// /api/sd/quotations access (SD-UC-053, BC-BR-214). The rules and the database behaviour are covered by the Domain tests and the
/// QuotationServiceTests on real PostgreSQL; these check that the screen guards every route before anything is read.
/// </summary>
public class QuotationApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly SaveQuotationRequest Quotation = new(
        1, new DateOnly(2026, 11, 5), null, "USD", null, null, null, null, null, null, null, null, null, null, [], null);

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Routes_WithoutTheScreen_Return403()
    {
        var client = factory.NonAdmin();

        var responses = new[]
        {
            await client.GetAsync(QuotationRoutes.Base),
            await client.GetAsync($"{QuotationRoutes.Base}/1"),
            await client.PostAsJsonAsync(QuotationRoutes.Base, Quotation),
            await client.PutAsJsonAsync($"{QuotationRoutes.Base}/1", Quotation),
            await client.DeleteAsync($"{QuotationRoutes.Base}/1?updatedAt=2026-11-05T00:00:00Z"),
            await client.PostAsJsonAsync($"{QuotationRoutes.Base}/1/{QuotationRoutes.Lost}", new MarkQuotationLostRequest("Price", DateTimeOffset.UnixEpoch)),
            await client.PostAsJsonAsync($"{QuotationRoutes.Base}/1/{QuotationRoutes.Reopen}", new ReopenQuotationRequest(DateTimeOffset.UnixEpoch)),
            await client.GetAsync($"{QuotationRoutes.Base}/1/{QuotationRoutes.Print}"),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task List_WithoutSignIn_Returns401()
    {
        using var response = await factory.CreateClient().GetAsync(QuotationRoutes.Base);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
