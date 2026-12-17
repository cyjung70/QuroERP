using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Mm.PurchaseRequests;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Mm.PurchaseOrders;
using QuroErp.Contracts.Mm.PurchaseRequests;

namespace QuroErp.Api.Tests.Mm.PurchaseRequests;

/// <summary>
/// /api/mm/purchase-requests access (MM-UC-031, BC-BR-214). The rules and the database behaviour are covered by the Domain tests and
/// the PurchaseRequestServiceTests on real PostgreSQL; these check that every change needs Full Access before anything is read, and
/// that the requester comes from the sign-in, not the body (MM-BR-551).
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

    [Fact, Trait("Id", "MM-UT-551"), Trait("Rule", "MM-BR-551")]
    public async Task Save_TakesTheSignedInUserAsRequester_IgnoresARequesterInTheBody_AndAChangeKeepsIt()
    {
        var requests = new InMemoryPurchaseRequestRepository();
        await using var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IPurchaseRequestRepository>(requests)));
        var kim = host.CreateClient();
        kim.DefaultRequestHeaders.Authorization = (await factory.AdminAsync()).DefaultRequestHeaders.Authorization;
        var plain = await SignInAsync(host.CreateClient(), ApiFactory.PlainAdminUserId);

        // The body names another requester; it is no request property, so it is ignored
        using var created = await kim.PostAsync(PurchaseRequestRoutes.Base, Json(
            """{"requesterId":17,"requestDt":"2026-12-14","needDt":"2026-12-20","lines":[{"itemId":1,"qty":2,"warehouseId":1}]}"""));
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var pr = (await created.Content.ReadFromJsonAsync<PurchaseRequestDto>())!;

        using var changed = await plain.PutAsync($"{PurchaseRequestRoutes.Base}/{pr.Id}", Json(
            $$"""{"requesterId":17,"requestDt":"2026-12-14","needDt":"2026-12-21","lines":[{"id":{{pr.Lines[0].Id}},"itemId":1,"qty":3,"warehouseId":1}],"updatedAt":"{{pr.UpdatedAt:O}}"}"""));
        changed.StatusCode.Should().Be(HttpStatusCode.OK, await changed.Content.ReadAsStringAsync());
        var saved = (await changed.Content.ReadFromJsonAsync<PurchaseRequestDto>())!;

        pr.RequesterId.Should().Be(7, "the signed-in user kim saved the new request");
        (saved.RequesterId, saved.UpdatedBy, saved.NeedDt, saved.Lines[0].Qty)
            .Should().Be((7L, ApiFactory.PlainAdminUserId, new DateOnly(2026, 12, 21), 3m), "another user's change keeps the requester");
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<HttpClient> SignInAsync(HttpClient client, string userId)
    {
        using var response = await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, userId, ApiFactory.Password));
        response.EnsureSuccessStatusCode();
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
