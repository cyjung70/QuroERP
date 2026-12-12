using System.Net;
using FluentAssertions;
using QuroErp.Contracts.Mm.UnplannedReceipts;

namespace QuroErp.Api.Tests.Mm.UnplannedReceipts;

/// <summary>
/// /api/mm/unplanned-receipts/line-uploads access (MM-UC-024). The file rules and the database behaviour are covered by the
/// Domain tests and the UnplannedReceiptLineUploadServiceTests on real PostgreSQL.
/// </summary>
public class UnplannedReceiptLineUploadApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Upload_WithoutTheScreen_Returns403()
    {
        using var file = new MultipartFormDataContent { { new StringContent("BOLT,1,1"), UnplannedReceiptRoutes.LineUploadFormField, "lines.csv" } };

        using var response = await factory.NonAdmin().PostAsync(
            $"{UnplannedReceiptRoutes.Base}/{UnplannedReceiptRoutes.LineUploads}?warehouseId=1", file);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Upload_WithoutSignIn_Returns401()
    {
        using var file = new MultipartFormDataContent { { new StringContent("BOLT,1,1"), UnplannedReceiptRoutes.LineUploadFormField, "lines.csv" } };

        using var response = await factory.CreateClient().PostAsync(
            $"{UnplannedReceiptRoutes.Base}/{UnplannedReceiptRoutes.LineUploads}?warehouseId=1", file);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
