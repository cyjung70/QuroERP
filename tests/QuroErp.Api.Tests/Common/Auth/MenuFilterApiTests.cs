using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Common.Auth;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Common.Auth;

/// <summary>Menu filters registered by the host on GET /api/auth/me (BC-BR-020, app-shell.md 5, TASK-CORE-125).</summary>
public class MenuFilterApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task Me_NoFilterRegistered_ReturnsTheMenusAsBefore()
    {
        var me = await MeAsync(factory.CreateClient());

        me.Menus.Should().ContainSingle().Which.MenuCode.Should().Be("BC01");
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task Me_FilterRegistered_RemovesItsMenuWithTheLicenseStateNow()
    {
        var license = new ChangingLicense();
        using var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddSingleton<ILicenseStateProvider>(license);
            services.AddSingleton<IMenuFilter, KeepAllFilter>();
            services.AddScoped<IMenuFilter, NoLicenseHidesBc01>();
        }));
        var client = host.CreateClient();

        (await MeAsync(client)).Menus.Should().BeEmpty();

        // The token still says NONE; the filter reads the provider at this call
        license.LicenseState = LicenseStates.Valid;
        (await MeAsync(client, signIn: false)).Menus.Should().ContainSingle().Which.MenuCode.Should().Be("BC01");
    }

    private static async Task<MeResponse> MeAsync(HttpClient client, bool signIn = true)
    {
        if (signIn)
        {
            using var response = await client.PostAsJsonAsync(AuthRoutes.Login,
                new LoginRequest(ApiFactory.CompanyCode, ApiFactory.UserId, ApiFactory.Password));
            response.EnsureSuccessStatusCode();
            var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        }
        return (await client.GetFromJsonAsync<MeResponse>(AuthRoutes.Me))!;
    }

    private sealed class KeepAllFilter : IMenuFilter
    {
        public ValueTask<IReadOnlyList<AuthMenu>> FilterAsync(
            IReadOnlyList<AuthMenu> menus, MenuFilterContext context, CancellationToken cancellationToken) => ValueTask.FromResult(menus);
    }

    private sealed class NoLicenseHidesBc01(ILicenseStateProvider license) : IMenuFilter
    {
        public ValueTask<IReadOnlyList<AuthMenu>> FilterAsync(
            IReadOnlyList<AuthMenu> menus, MenuFilterContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<AuthMenu>>(license.LicenseState == LicenseStates.None
                ? menus.Where(m => m.MenuCode != "BC01").ToList()
                : menus);
    }

    private sealed class ChangingLicense : ILicenseStateProvider
    {
        public string LicenseState { get; set; } = LicenseStates.None;
    }
}
