using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Web.Auth;

namespace QuroErp.Web.Tests.Auth;

/// <summary>
/// Refresh of the internal token while the Web session lives (security.md "인증 경로", TASK-CORE-016, BC-BR-130),
/// with the clock fixed by FakeTimeProvider.
/// </summary>
public class TokenRefreshTests : BunitContext
{
    private static readonly DateTimeOffset Start = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private readonly FakeTimeProvider _clock = new(Start);
    private readonly FakeRefreshApi _api;
    private readonly AccessTokenStore _store;
    private readonly string _sessionId;

    public TokenRefreshTests()
    {
        _api = new FakeRefreshApi(_clock);
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(http => http.BaseAddress = new Uri("http://api.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _api);
        var auth = AddAuthorization();
        _store = Services.GetRequiredService<AccessTokenStore>();
        _sessionId = _store.Add(Login("token-0", Start + Lifetime), TimeSpan.FromHours(2));
        auth.SetAuthorized("kim");
        auth.SetClaims(new Claim(WebAuthClaims.SessionId, _sessionId));
    }

    [Fact, Trait("Id", "CORE-016-UT-01")]
    public async Task GetAsync_MoreThan10MinutesLeft_KeepsTheTokenWithoutCallingTheApi()
    {
        _clock.Advance(TimeSpan.FromMinutes(19) + TimeSpan.FromSeconds(59));

        var token = await Provider().GetAsync(CancellationToken.None);

        token.Should().Be("token-0");
        _api.Calls.Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-016-UT-02")]
    public async Task GetAsync_From10MinutesBeforeExpiry_RefreshesAndStoresTheNewToken()
    {
        _clock.Advance(TimeSpan.FromMinutes(20));

        var token = await Provider().GetAsync(CancellationToken.None);

        token.Should().Be("token-1");
        _api.Calls.Should().Equal("token-0");
        _store.Get(_sessionId)!.ExpiresAt.Should().Be(Start.AddMinutes(50));

        // The new token is good for another 20 minutes before the next refresh
        _clock.Advance(TimeSpan.FromMinutes(19));
        (await Provider().GetAsync(CancellationToken.None)).Should().Be("token-1");
        _clock.Advance(TimeSpan.FromMinutes(1));
        (await Provider().GetAsync(CancellationToken.None)).Should().Be("token-2");
        _api.Calls.Should().Equal("token-0", "token-1");
    }

    [Fact, Trait("Id", "CORE-016-UT-03")]
    public async Task GetAsync_SessionEnded_DoesNotRefresh()
    {
        var idleSession = _store.Add(Login("token-idle", Start + Lifetime), TimeSpan.FromMinutes(15));
        _clock.Advance(TimeSpan.FromMinutes(25));

        var token = await new AccessTokenRefresher(_store, Services.GetRequiredService<AuthApiClient>(), _clock)
            .GetAsync(idleSession, CancellationToken.None);

        token.Should().Be(SessionToken.Ended);
        _api.Calls.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-130")]
    public async Task GetAsync_RefreshRefused_ClearsTheSessionAndGoesToTheLoginPage()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/bc/item");
        _api.Refuse = true;
        _clock.Advance(TimeSpan.FromMinutes(25));

        var token = await Provider().GetAsync(CancellationToken.None);

        token.Should().BeNull();
        _api.Calls.Should().Equal("token-0");
        _store.Get(_sessionId).Should().BeNull();
        navigation.Uri.Should().Be("http://localhost/bc/login?ReturnUrl=%2Fbc%2Fitem");
    }

    [Fact, Trait("Id", "CORE-016-UT-04")]
    public void IsDue_ExactlyAtTheRefreshWindow()
    {
        var login = Login("token", Start + Lifetime);

        AccessTokenRefresher.RefreshBefore.Should().Be(TimeSpan.FromMinutes(10));
        AccessTokenRefresher.IsDue(login, Start.AddMinutes(20).AddTicks(-1)).Should().BeFalse();
        AccessTokenRefresher.IsDue(login, Start.AddMinutes(20)).Should().BeTrue();
    }

    private AccessTokenProvider Provider() => Services.GetRequiredService<AccessTokenProvider>();

    private static LoginResponse Login(string token, DateTimeOffset expiresAt) =>
        new(token, expiresAt, "kim", "Kim", "user", false, "ko");

    /// <summary>POST api/auth/refresh: a new token good for 30 minutes from the fake clock, or 401 when refused.</summary>
    private sealed class FakeRefreshApi(TimeProvider clock) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];

        public bool Refuse { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri!.AbsolutePath.Should().Be("/" + AuthRoutes.Refresh);
            Calls.Add(request.Headers.Authorization!.Parameter!);
            return Task.FromResult(Refuse
                ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(Login($"token-{Calls.Count}", clock.GetUtcNow() + Lifetime)),
                });
        }
    }
}
