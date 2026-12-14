using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using QuroErp.Application.Bc.Roles;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Common.Auth;

/// <summary>
/// GET /api/auth/screen-access (TASK-CORE-077): read and write access of a screen path for any signed-in caller, decided like the
/// API screen path policy (BC-BR-214, security.md "화면 쓰기 권한").
/// </summary>
public class ScreenAccessApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "BC-UT-214"), Trait("Id", "CORE-077-AT-01")]
    public async Task AdminRole_WritesOnlyWhereItHasAMenuWithFullAccess()
    {
        var client = await factory.AdminAsync();

        (await AccessAsync(client, ScreenPaths.Item)).Should().Be(new ScreenAccessResponse(true, true));
        (await AccessAsync(client, "/zz/none")).Should().Be(new ScreenAccessResponse(false, false), "admin has no exception without a menu");
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Id", "CORE-077-AT-02")]
    public async Task ARoleWithReadOnlyMenus_ReadsButDoesNotWrite()
    {
        // The profile user's role "user" has the item menu without Full Access, and no user management menu
        var client = await SignInAsync(factory, ApiFactory.ProfileUserId);

        (await AccessAsync(client, ScreenPaths.Item)).Should().Be(new ScreenAccessResponse(true, false));
        (await AccessAsync(client, "/bc/user")).Should().Be(new ScreenAccessResponse(false, false));
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Id", "CORE-077-AT-03")]
    public async Task ANonAdminRoleWithFullAccess_Writes_AndTheAnswerMatchesTheScreenPolicy()
    {
        await using var fresh = new ApiFactory();
        fresh.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.Customer, true)));
        fresh.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(ScreenPaths.Vendor, false)));
        var client = fresh.NonAdmin();

        (await AccessAsync(client, ScreenPaths.Customer)).Should().Be(new ScreenAccessResponse(true, true));
        (await AccessAsync(client, ScreenPaths.Vendor.ToUpperInvariant())).Should().Be(new ScreenAccessResponse(true, false));
        (await AccessAsync(client, ScreenPaths.Item)).Should().Be(new ScreenAccessResponse(false, false));
    }

    [Fact, Trait("Id", "CORE-077-AT-04")]
    public async Task WithoutAPath_Returns400CommonE005_AndWithoutSignIn401()
    {
        using var missing = await (await factory.AdminAsync()).GetAsync(AuthRoutes.ScreenAccess);
        using var anonymous = await factory.CreateClient().GetAsync(AuthRoutes.ScreenAccessOf(ScreenPaths.Item));

        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await missing.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-005");
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact, Trait("Id", "CORE-077-AT-05")]
    public async Task IsNotRateLimited_LikeTheSignInEndpoints()
    {
        // The Web asks it for every user from one address, so the per-IP limit of /api/auth/* would block sign-in
        await using var limited = new ApiFactory();
        using var host = limited.WithWebHostBuilder(b => b.UseSetting("Auth:RateLimit:PerMinute", "2"));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(AuthRoutes.ApiKeyHeader, ApiFactory.ApiKey);

        for (var i = 0; i < 5; i++)
        {
            using var response = await client.GetAsync(AuthRoutes.ScreenAccessOf(ScreenPaths.Item));
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }

    private static async Task<ScreenAccessResponse> AccessAsync(HttpClient client, string screenPath) =>
        (await client.GetFromJsonAsync<ScreenAccessResponse>(AuthRoutes.ScreenAccessOf(screenPath)))!;

    private static async Task<HttpClient> SignInAsync(ApiFactory host, string userId)
    {
        var client = host.CreateClient();
        using var response = await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, userId, ApiFactory.Password));
        response.EnsureSuccessStatusCode();
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
