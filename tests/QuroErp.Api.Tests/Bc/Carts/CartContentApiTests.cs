using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Bc.Carts;
using QuroErp.Application.Bc.Roles;
using QuroErp.Contracts.Bc.Carts;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Bc.Carts;

/// <summary>
/// GET /api/bc/carts/{cartNo}/items and /api/bc/carts/items (TASK-BC-039, BC-UC-020): my cart lines only, by cart number or all, in
/// cart, item and sequence order. The rules are covered by CartContentTests and on real PostgreSQL by CartRepositoryTests.
/// </summary>
public class CartContentApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private InMemoryCartRepository Repository => (InMemoryCartRepository)factory.Services.GetRequiredService<ICartRepository>();

    [Fact, Trait("Id", "BC-UC-020-T01"), Trait("Id", "SD-UT-601"), Trait("Rule", "SD-BR-601")]
    public async Task Items_AreOnlyTheSignedInUsersLines_AndTheUserComesFromTheToken()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<CartItemDto>>(CartRoutes.ItemsOf(1) + "?appUserId=16");

        // The other user's 9 is not there, even with an appUserId in the query
        rows!.Select(r => r.Qty).Should().Equal(4m, 2m, 5m);
        Repository.LastRead.Should().Be((7L, (int?)1));
    }

    [Fact, Trait("Id", "BC-UC-020-T02"), Trait("Id", "SD-UT-605"), Trait("Rule", "SD-BR-605")]
    public async Task Items_OfACartNumber_OrOfEveryCartNumberWithoutOne()
    {
        var client = await factory.AdminAsync();

        var two = await client.GetFromJsonAsync<List<CartItemDto>>(CartRoutes.ItemsOf(2));
        var all = await client.GetFromJsonAsync<List<CartItemDto>>(CartRoutes.ItemsOf(null));

        two!.Should().Equal(new CartItemDto(1, 2, 1, 1, "BOLT", "Hex Bolt", 1m));
        all!.Select(r => r.CartNo).Should().Equal(1, 1, 1, 2);
        Repository.LastRead.Should().Be((7L, (int?)null));
    }

    [Fact, Trait("Id", "BC-UC-020-T03"), Trait("Id", "SD-UT-605"), Trait("Rule", "SD-BR-605")]
    public async Task Items_AreOrderedByCartItemAndSequence_WithLineNumbers()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<CartItemDto>>(CartRoutes.ItemsOf(null));

        rows!.Select(r => (r.RowNo, r.CartNo, r.ItemCd, r.Seq)).Should().Equal(
            (1, 1, "BOLT", 3), (2, 1, "NUT", 2), (3, 1, "WASHER", 1), (4, 2, "BOLT", 1));
    }

    [Fact, Trait("Id", "SD-UT-601"), Trait("Rule", "SD-BR-601")]
    public async Task WithoutSignIn_OrAsAnApiClientWithoutAUser_Returns401()
    {
        using var anonymous = await factory.CreateClient().GetAsync(CartRoutes.ItemsOf(null));
        using var apiClient = await factory.NonAdmin().GetAsync(CartRoutes.ItemsOf(1));

        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        apiClient.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact, Trait("Id", "BC-UC-020-T04"), Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public async Task WithoutTheCartContentsMenu_BothReadsReturn403_EvenWithFullAccessOnTheCart()
    {
        await using var fresh = Granted(new RoleMenuGrant(ScreenPaths.Cart, true));
        var client = await UserAsync(fresh);

        foreach (var url in new[] { CartRoutes.ItemsOf(1), CartRoutes.ItemsOf(null) })
        {
            using var response = await client.GetAsync(url);

            response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-007");
        }
    }

    [Fact, Trait("Id", "BC-UC-020-T04"), Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public async Task WithTheCartContentsMenuReadOnly_BothReadsReturn200_ButTheCartDoesNotOpen()
    {
        await using var fresh = Granted(new RoleMenuGrant(ScreenPaths.CartDetail, false));
        var client = await UserAsync(fresh);

        (await client.GetAsync(CartRoutes.ItemsOf(1))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync(CartRoutes.ItemsOf(null))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync(CartRoutes.SummaryOf(1))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "BC-UC-020-T02")]
    public async Task ACartNumberThatIsNotANumber_IsNotFound()
    {
        var client = await factory.AdminAsync();

        using var response = await client.GetAsync(CartRoutes.Base + "/x/items");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // A fresh host whose user role has the given screen too
    private static ApiFactory Granted(RoleMenuGrant grant)
    {
        var fresh = new ApiFactory();
        fresh.Roles.ExtraGrants.Add(("user", grant));
        return fresh;
    }

    private static async Task<HttpClient> UserAsync(ApiFactory factory)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, ApiFactory.ProfileUserId, ApiFactory.Password));
        response.EnsureSuccessStatusCode();
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
