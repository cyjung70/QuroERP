using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.StockCounts;

namespace QuroErp.Api.Tests.Mm.StockCounts;

/// <summary>
/// /api/mm/stock-counts access (MM-UC-006, BC-BR-214). The rules and the database behaviour are covered by the Domain tests and the
/// StockCountServiceTests on real PostgreSQL; these check that the screen guards every change before anything is read.
/// </summary>
public class StockCountApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly SaveStockCountRequest Request =
        new(null, 1, null, [new SaveStockCountLineRequest(1, 1m)], DateTimeOffset.UtcNow);

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Changes_WithoutTheScreen_Return403()
    {
        var client = factory.NonAdmin();

        var responses = new[]
        {
            await client.PostAsJsonAsync(StockCountRoutes.Base, Request),
            await client.PutAsJsonAsync("api/mm/stock-counts/1", Request),
            await client.DeleteAsync("api/mm/stock-counts/1?updatedAt=2026-11-10T00:00:00Z"),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Reads_WithoutSignIn_Return401()
    {
        var client = factory.CreateClient();

        var responses = new[]
        {
            await client.GetAsync(StockCountRoutes.Base),
            await client.GetAsync("api/mm/stock-counts/1"),
            await client.GetAsync(StockCountRoutes.Sheet + "?warehouseId=1"),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Unauthorized);
    }
}
