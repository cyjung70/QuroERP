using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.UnplannedReceipts;

namespace QuroErp.Api.Tests.Mm.UnplannedReceipts;

/// <summary>
/// /api/mm/unplanned-receipts access (MM-UC-005, BC-BR-214). The rules and the database behaviour are covered by the Domain tests and
/// the UnplannedReceiptServiceTests on real PostgreSQL; these check that the screen guards every change before anything is read.
/// </summary>
public class UnplannedReceiptApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly SaveUnplannedReceiptRequest Request =
        new(null, "SALES", "KIM", null, 1, [new SaveUnplannedReceiptLineRequest(null, 1, 1m, 0m)], DateTimeOffset.UtcNow);

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Changes_WithoutTheScreen_Return403()
    {
        var client = factory.NonAdmin();
        using var file = new MultipartFormDataContent { { new StringContent("A,1,1"), UnplannedReceiptRoutes.LineFileFormField, "lines.csv" } };

        var responses = new[]
        {
            await client.PostAsJsonAsync(UnplannedReceiptRoutes.Base, Request),
            await client.PutAsJsonAsync("api/mm/unplanned-receipts/1", Request),
            await client.DeleteAsync("api/mm/unplanned-receipts/1?updatedAt=2026-11-10T00:00:00Z"),
            await client.PostAsync(UnplannedReceiptRoutes.LineFile + "?warehouseId=1", file),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Reads_WithoutSignIn_Return401()
    {
        var client = factory.CreateClient();

        var responses = new[]
        {
            await client.GetAsync(UnplannedReceiptRoutes.Base),
            await client.GetAsync("api/mm/unplanned-receipts/1"),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Unauthorized);
    }
}
