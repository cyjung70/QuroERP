using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using QuroErp.Api.Common.Auth;
using QuroErp.Contracts.Common.Auth;

namespace QuroErp.Api.Tests.Common.Auth;

/// <summary>Internal token lifetime of 30 minutes on login and refresh (security.md "인증 경로", TASK-CORE-016).</summary>
public sealed class TokenLifetimeTests : IClassFixture<ApiFactory>, IDisposable
{
    // Whole seconds of the real time: the JWT carries seconds, and the bearer check may read either clock
    private static readonly DateTimeOffset Start = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    private readonly FakeTimeProvider _clock = new(Start);
    private readonly WebApplicationFactory<Program> _host;

    public TokenLifetimeTests(ApiFactory factory) =>
        _host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(_clock)));

    public void Dispose() => _host.Dispose();

    [Fact, Trait("Id", "CORE-016-UT-05")]
    public void JwtLifetime_DefaultsTo30Minutes() =>
        new JwtOptions().Lifetime.Should().Be(TimeSpan.FromMinutes(30));

    [Fact, Trait("Id", "CORE-016-IT-01")]
    public async Task LoginAndRefresh_IssueTokensThatExpire30MinutesLater()
    {
        var client = _host.CreateClient();
        using var response = await client.PostAsJsonAsync(AuthRoutes.Login,
            new LoginRequest(ApiFactory.CompanyCode, ApiFactory.UserId, ApiFactory.Password));
        response.EnsureSuccessStatusCode();
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;

        login.ExpiresAt.Should().Be(Start.AddMinutes(30));
        new JsonWebToken(login.AccessToken).ValidTo.Should().Be(Start.AddMinutes(30).UtcDateTime);

        // The Web refreshes from 10 minutes before the expiry; the new token runs 30 minutes from then
        _clock.Advance(TimeSpan.FromMinutes(20));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        using var refresh = await client.PostAsync(AuthRoutes.Refresh, null);

        refresh.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshed = (await refresh.Content.ReadFromJsonAsync<LoginResponse>())!;
        refreshed.ExpiresAt.Should().Be(Start.AddMinutes(50));
        new JsonWebToken(refreshed.AccessToken).ValidTo.Should().Be(Start.AddMinutes(50).UtcDateTime);
    }
}
