using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.PurchaseOrders;
using QuroErp.Contracts.Mm.PurchaseRequests;

namespace QuroErp.Api.Tests.Mm.PurchaseRequests;

/// <summary>
/// /api/mm/purchase-requests access (MM-UC-031, BC-BR-214). The rules and the database behaviour are covered by the Domain tests and
/// the PurchaseRequestServiceTests on real PostgreSQL; these check that every change needs Full Access before anything is read.
/// </summary>
public class PurchaseRequestApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateTimeOffset UpdatedAt = DateTimeOffset.Parse("2026-12-14T00:00:00Z", CultureInfo.InvariantCulture);

    private static readonly SavePurchaseRequestRequest Request = new()
    {
        RequestDt = new DateOnly(2026, 12, 14),
        NeedDt = new DateOnly(2026, 12, 20),
        Lines = [new() { ItemId = 1, Qty = 1m, WarehouseId = 1 }],
        UpdatedAt = UpdatedAt,
    };

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Changes_WithoutFullAccess_Return403()
    {
        var client = factory.NonAdmin();

        var responses = new[]
        {
            await client.PostAsJsonAsync(PurchaseRequestRoutes.Base, Request),
            await client.PutAsJsonAsync($"{PurchaseRequestRoutes.Base}/1", Request),
            await client.DeleteAsync($"{PurchaseRequestRoutes.Base}/1?updatedAt=2026-12-14T00:00:00Z"),
            await client.PostAsJsonAsync($"{PurchaseRequestRoutes.Base}/1/{PurchaseRequestRoutes.Close}", new PurchaseRequestActionRequest(UpdatedAt)),
            await client.PostAsJsonAsync($"{PurchaseRequestRoutes.Base}/1/{PurchaseRequestRoutes.Reopen}", new PurchaseRequestActionRequest(UpdatedAt)),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Reads_WithoutTheScreen_Return403_AndWithoutSignIn_Return401()
    {
        var client = factory.NonAdmin();

        (await client.GetAsync(PurchaseRequestRoutes.Base)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{PurchaseRequestRoutes.Base}/1")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{PurchaseOrderRoutes.Base}/{PurchaseOrderRoutes.OpenRequestLines}?vendorId=1")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient().GetAsync(PurchaseRequestRoutes.Base)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
