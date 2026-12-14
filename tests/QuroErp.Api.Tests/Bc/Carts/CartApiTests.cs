using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Bc.Carts;
using QuroErp.Contracts.Common.Auth;

namespace QuroErp.Api.Tests.Bc.Carts;

/// <summary>
/// /api/bc/carts (BC-UC-017, SD-BR-601~604). The cart belongs to the token's user: kim (7) and plain (17) are both admins with Full
/// Access on the cart menu. Each test uses its own factory, so carts start empty.
/// </summary>
public class CartApiTests
{
    private const long Kim = 7;
    private const long Plain = 17;

    [Fact, Trait("Id", "BC-UC-017-T01"), Trait("Rule", "SD-BR-602")]
    public async Task Add_PlatingRItem_Returns200WithTheCart_AndAddsALine()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var response = await client.PostAsJsonAsync(CartRoutes.ItemsOf(1), new AddCartItemRequest("cbolt", 2.5m));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<CartSummaryDto>()).Should().Be(new CartSummaryDto(1, 2.5m, 1));
        factory.Carts.Lines.Should().ContainSingle().Which.Should().BeEquivalentTo(new { AppUserId = Kim, CartNo = 1, Seq = 1, ItemId = 610L, Qty = 2.5m });
    }

    [Fact, Trait("Id", "BC-UC-017-T02"), Trait("Rule", "SD-BR-602")]
    public async Task Add_ItemWithoutPlating_IsAdded()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var response = await client.PostAsJsonAsync(CartRoutes.ItemsOf(2), new AddCartItemRequest("CNUT", 1));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        factory.Carts.Lines.Should().ContainSingle().Which.ItemId.Should().Be(620);
    }

    [Theory, Trait("Id", "BC-UC-017-T03"), Trait("Rule", "SD-BR-602")]
    [InlineData("0")]
    [InlineData("-3")]
    public async Task Add_ZeroOrNegativeQty_Returns422SdE602_AndAddsNothing(string qty)
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var response = await client.PostAsJsonAsync(
            CartRoutes.ItemsOf(1), new AddCartItemRequest("CBOLT", decimal.Parse(qty, System.Globalization.CultureInfo.InvariantCulture)));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var problem = await response.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("SD-E-602");
        problem.GetProperty("args")[0].GetString().Should().Be("CBOLT");
        factory.Carts.Lines.Should().BeEmpty();
    }

    [Theory, Trait("Id", "BC-UC-017-T04"), Trait("Rule", "SD-BR-602")]
    [InlineData("COLD")]
    [InlineData("NOPE")]
    public async Task Add_GroupWithOnlyItemsNotInUseOrOtherPlating_Returns422SdE602(string group)
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var response = await client.PostAsJsonAsync(CartRoutes.ItemsOf(1), new AddCartItemRequest(group, 1));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("SD-E-602");
        factory.Carts.Lines.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-017-T05"), Trait("Rule", "SD-BR-603")]
    public async Task Add_TheSameItemTwice_MakesTwoLines()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var first = await client.PostAsJsonAsync(CartRoutes.ItemsOf(1), new AddCartItemRequest("CBOLT", 1));
        using var second = await client.PostAsJsonAsync(CartRoutes.ItemsOf(1), new AddCartItemRequest("CBOLT", 4));
        var summary = await client.GetFromJsonAsync<CartSummaryDto>(CartRoutes.SummaryOf(1));

        second.StatusCode.Should().Be(HttpStatusCode.OK);
        factory.Carts.Lines.Select(l => (l.Seq, l.ItemId, l.Qty)).Should().Equal((1, 610L, 1m), (2, 610L, 4m));
        summary.Should().Be(new CartSummaryDto(1, 5, 2));
    }

    [Fact, Trait("Id", "BC-UC-017-T06"), Trait("Rule", "SD-BR-604"), Trait("Rule", "SD-BR-601")]
    public async Task Clear_Returns204_AndEmptiesOnlyMyCartOfThatNumber()
    {
        await using var factory = new ApiFactory();
        var kim = await factory.AdminAsync();
        var plain = await factory.PlainAdminAsync();
        (await kim.PostAsJsonAsync(CartRoutes.ItemsOf(1), new AddCartItemRequest("CBOLT", 1))).EnsureSuccessStatusCode();
        (await kim.PostAsJsonAsync(CartRoutes.ItemsOf(2), new AddCartItemRequest("CBOLT", 2))).EnsureSuccessStatusCode();
        (await plain.PostAsJsonAsync(CartRoutes.ItemsOf(1), new AddCartItemRequest("CNUT", 3))).EnsureSuccessStatusCode();

        using var response = await kim.DeleteAsync(CartRoutes.ItemsOf(1));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        factory.Carts.Lines.Select(l => (l.AppUserId, l.CartNo)).Should().BeEquivalentTo([(Kim, 2), (Plain, 1)]);
    }

    [Fact, Trait("Id", "SD-UT-601"), Trait("Rule", "SD-BR-601")]
    public async Task Summary_ShowsOnlyMyCartOfThatNumber()
    {
        await using var factory = new ApiFactory();
        var kim = await factory.AdminAsync();
        var plain = await factory.PlainAdminAsync();
        (await plain.PostAsJsonAsync(CartRoutes.ItemsOf(1), new AddCartItemRequest("CNUT", 3))).EnsureSuccessStatusCode();
        (await kim.PostAsJsonAsync(CartRoutes.ItemsOf(3), new AddCartItemRequest("CBOLT", 2))).EnsureSuccessStatusCode();

        var kimCart1 = await kim.GetFromJsonAsync<CartSummaryDto>(CartRoutes.SummaryOf(1));
        var kimCart3 = await kim.GetFromJsonAsync<CartSummaryDto>(CartRoutes.SummaryOf(3));
        var plainCart1 = await plain.GetFromJsonAsync<CartSummaryDto>(CartRoutes.SummaryOf(1));

        kimCart1.Should().Be(new CartSummaryDto(1, 0, 0));
        kimCart3.Should().Be(new CartSummaryDto(3, 2, 1));
        plainCart1.Should().Be(new CartSummaryDto(1, 3, 1));
    }

    [Theory, Trait("Id", "SD-UT-601"), Trait("Rule", "SD-BR-601")]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("DELETE")]
    public async Task ACartNumberThatIsNotACartNoCode_Returns422CommonE002(string method)
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var response = method switch
        {
            "GET" => await client.GetAsync(CartRoutes.SummaryOf(9)),
            "POST" => await client.PostAsJsonAsync(CartRoutes.ItemsOf(9), new AddCartItemRequest("CBOLT", 1)),
            _ => await client.DeleteAsync(CartRoutes.ItemsOf(9)),
        };

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-002");
        factory.Carts.Lines.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-017"), Trait("Rule", "SD-BR-601")]
    public async Task WithoutToken_Returns401_AndAUserWithoutTheCartMenu_Returns403()
    {
        await using var factory = new ApiFactory();
        var user = await LoginAsync(factory, ApiFactory.ProfileUserId);

        using var anonymous = await factory.CreateClient().GetAsync(CartRoutes.SummaryOf(1));
        using var read = await user.GetAsync(CartRoutes.SummaryOf(1));
        using var add = await user.PostAsJsonAsync(CartRoutes.ItemsOf(1), new AddCartItemRequest("CBOLT", 1));
        using var clear = await user.DeleteAsync(CartRoutes.ItemsOf(1));

        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        read.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        add.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        clear.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        factory.Carts.Lines.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-017"), Trait("Rule", "SD-BR-601")]
    public async Task AnApiKeyCaller_HasNoCart_AndIsRefused()
    {
        await using var factory = new ApiFactory();

        using var response = await factory.NonAdmin().PostAsJsonAsync(CartRoutes.ItemsOf(1), new AddCartItemRequest("CBOLT", 1));

        response.IsSuccessStatusCode.Should().BeFalse();
        factory.Carts.Lines.Should().BeEmpty();
    }

    private static async Task<HttpClient> LoginAsync(ApiFactory factory, string userId)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, userId, ApiFactory.Password));
        response.EnsureSuccessStatusCode();
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
