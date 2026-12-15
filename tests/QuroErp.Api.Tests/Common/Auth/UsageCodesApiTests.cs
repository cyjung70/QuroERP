using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using QuroErp.Api.Common.Auth;
using QuroErp.Application;
using QuroErp.Application.Common.Auth;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Common.Auth;

/// <summary>
/// Edition, license state and client type on the token claims, the login response, the login log and the request log scope
/// (BC-BR-018, BC-BR-019, TASK-CORE-124).
/// </summary>
public class UsageCodesApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "BC-UT-018"), Trait("Rule", "BC-BR-018")]
    public async Task Login_BodySendsEditionAndLicenseState_ServerValuesWin()
    {
        var client = factory.CreateClient();
        var body = $$"""
            {"companyCode":"{{ApiFactory.CompanyCode}}","loginId":"{{ApiFactory.UserId}}","password":"{{ApiFactory.Password}}",
             "edition":"ENTERPRISE","licenseState":"VALID","license_state":"VALID","clientType":"ai"}
            """;

        using var response = await client.PostAsync(AuthRoutes.Login, new StringContent(body, Encoding.UTF8, "application/json"));

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        json.Should().Contain("\"edition\":\"COMMUNITY\"").And.Contain("\"licenseState\":\"NONE\"");
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        Claims(login.AccessToken).Should().Contain(
            [(AuthClaims.Edition, Editions.Community), (AuthClaims.LicenseState, LicenseStates.None), (AuthClaims.ClientType, ClientTypes.Ai)]);
        factory.LoginLogs.Last(l => l.EventType == LoginEvents.LoginOk).Should().BeEquivalentTo(
            new { Edition = Editions.Community, LicenseState = LicenseStates.None, ClientType = ClientTypes.Ai });
    }

    [Fact, Trait("Id", "BC-UT-019"), Trait("Rule", "BC-BR-019")]
    public async Task Login_ExistingFieldsUnchanged_AndUnknownClientTypeIsWeb()
    {
        var login = await LoginAsync(factory.CreateClient(), "MOBILE");

        login.UserId.Should().Be(ApiFactory.UserId);
        login.CompanyCode.Should().Be(ApiFactory.CompanyCode);
        Claims(login.AccessToken).Should().Contain((AuthClaims.ClientType, ClientTypes.Web))
            .And.Contain(c => c.Type == AuthClaims.Company).And.Contain(c => c.Type == AuthClaims.TokenVersion);
    }

    [Fact, Trait("Id", "BC-UT-019"), Trait("Rule", "BC-BR-019")]
    public async Task Refresh_HeaderClientType_IsTheNewClaim_OtherwiseTheTokensOwn()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await LoginAsync(client, ClientTypes.Ai)).AccessToken);

        var kept = await RefreshAsync(client, null);
        var changed = await RefreshAsync(client, ClientTypes.Interface);

        Claims(kept.AccessToken).Should().Contain([(AuthClaims.ClientType, ClientTypes.Ai), (AuthClaims.Edition, Editions.Community)]);
        Claims(changed.AccessToken).Should().Contain((AuthClaims.ClientType, ClientTypes.Interface));
        changed.Edition.Should().Be(Editions.Community);
        changed.LicenseState.Should().Be(LicenseStates.None);
    }

    [Fact, Trait("Id", "BC-UT-018"), Trait("Rule", "BC-BR-018")]
    public async Task AnotherEditionRegistered_ResponseClaimsAndLogUseIt()
    {
        using var enterprise = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEditionInfo>(new EnterpriseEdition());
            services.AddSingleton<ILicenseStateProvider>(new ValidLicense());
        }));

        var login = await LoginAsync(enterprise.CreateClient(), null);

        login.Edition.Should().Be(Editions.Enterprise);
        login.LicenseState.Should().Be(LicenseStates.Valid);
        Claims(login.AccessToken).Should().Contain([(AuthClaims.Edition, Editions.Enterprise), (AuthClaims.LicenseState, LicenseStates.Valid)]);
        factory.LoginLogs.Should().Contain(l => l.Edition == Editions.Enterprise && l.LicenseState == LicenseStates.Valid);
    }

    [Theory, Trait("Id", "BC-UT-018"), Trait("Rule", "BC-BR-018")]
    [InlineData(null, false, null, ClientTypes.Web)]
    [InlineData("bogus", false, null, ClientTypes.Web)]
    [InlineData(null, true, null, ClientTypes.Api)]
    [InlineData("AI", true, null, ClientTypes.Ai)]
    [InlineData(null, false, ClientTypes.Interface, ClientTypes.Interface)]
    [InlineData("WEB", false, ClientTypes.Ai, ClientTypes.Web)]
    public void ClientTypeResolver_HeaderThenApiKeyThenTokenClaim(string? header, bool apiKey, string? claim, string expected)
    {
        var context = new DefaultHttpContext();
        if (header is not null)
        {
            context.Request.Headers[AuthRoutes.ClientTypeHeader] = header;
        }
        var claims = claim is null ? [] : new[] { new Claim(AuthClaims.ClientType, claim) };
        context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, apiKey ? AuthenticationSetup.ApiKeyScheme : "Bearer"));

        ClientTypeResolver.Resolve(context).Should().Be(expected);
    }

    [Fact, Trait("Id", "BC-UT-019"), Trait("Rule", "BC-BR-019")]
    public async Task UsageLogScopeMiddleware_AddsTheThreePropertiesAroundTheRequest()
    {
        var logger = new ScopeLogger();
        object? scopeDuringRequest = null;
        var middleware = new UsageLogScopeMiddleware(_ =>
        {
            scopeDuringRequest = logger.Current;
            return Task.CompletedTask;
        }, logger);
        var context = new DefaultHttpContext();
        context.Request.Headers[AuthRoutes.ClientTypeHeader] = "interface";

        await middleware.InvokeAsync(context, new EnterpriseEdition(), new ValidLicense());

        scopeDuringRequest.Should().BeEquivalentTo(new Dictionary<string, object>
        {
            [UsageLogScopeMiddleware.EditionProperty] = Editions.Enterprise,
            [UsageLogScopeMiddleware.LicenseStateProperty] = LicenseStates.Valid,
            [UsageLogScopeMiddleware.ClientTypeProperty] = ClientTypes.Interface,
        });
        logger.Current.Should().BeNull("the scope ends with the request");
    }

    [Fact, Trait("Id", "BC-UT-019"), Trait("Rule", "BC-BR-019")]
    public void UsageLogScopeMiddleware_ApiKeyCallerWithoutHeader_IsApiOnTheCommunityHost()
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([], AuthenticationSetup.ApiKeyScheme)),
        };

        UsageLogScopeMiddleware.Properties(context, new CommunityEditionInfo(), new NoLicenseStateProvider()).Should().Equal(
            new Dictionary<string, object>
            {
                [UsageLogScopeMiddleware.EditionProperty] = Editions.Community,
                [UsageLogScopeMiddleware.LicenseStateProperty] = LicenseStates.None,
                [UsageLogScopeMiddleware.ClientTypeProperty] = ClientTypes.Api,
            });
    }

    [Fact, Trait("Id", "BC-UT-018"), Trait("Rule", "BC-BR-018")]
    public void AddApplication_RegistersTheCommunityDefaults()
    {
        using var provider = new ServiceCollection().AddApplication().BuildServiceProvider();

        provider.GetRequiredService<IEditionInfo>().Edition.Should().Be(Editions.Community);
        provider.GetRequiredService<ILicenseStateProvider>().LicenseState.Should().Be(LicenseStates.None);
    }

    [Fact, Trait("Id", "BC-UT-018"), Trait("Rule", "BC-BR-018")]
    public void AddApplication_AnotherImplementationRegisteredBeforeOrAfter_IsTheOneUsed()
    {
        var before = new ServiceCollection();
        before.AddSingleton<IEditionInfo>(new EnterpriseEdition());
        before.AddApplication();
        var after = new ServiceCollection().AddApplication();
        after.AddSingleton<ILicenseStateProvider>(new ValidLicense());

        using var first = before.BuildServiceProvider();
        using var second = after.BuildServiceProvider();

        first.GetRequiredService<IEditionInfo>().Edition.Should().Be(Editions.Enterprise);
        second.GetRequiredService<ILicenseStateProvider>().LicenseState.Should().Be(LicenseStates.Valid);
    }

    private static async Task<LoginResponse> LoginAsync(HttpClient client, string? clientType)
    {
        using var response = await client.PostAsJsonAsync(
            AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, ApiFactory.UserId, ApiFactory.Password, ClientType: clientType));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    private static async Task<LoginResponse> RefreshAsync(HttpClient client, string? clientType)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, AuthRoutes.Refresh);
        if (clientType is not null)
        {
            request.Headers.Add(AuthRoutes.ClientTypeHeader, clientType);
        }
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    private static List<(string Type, string Value)> Claims(string token) =>
        [.. new JsonWebTokenHandler().ReadJsonWebToken(token).Claims.Select(c => (c.Type, c.Value))];

    private sealed class EnterpriseEdition : IEditionInfo
    {
        public string Edition => Editions.Enterprise;
    }

    private sealed class ValidLicense : ILicenseStateProvider
    {
        public string LicenseState => LicenseStates.Valid;
    }

    /// <summary>Keeps the state of the open scope.</summary>
    private sealed class ScopeLogger : ILogger<UsageLogScopeMiddleware>
    {
        public object? Current { get; private set; }

        public IDisposable BeginScope<TState>(TState state) where TState : notnull
        {
            Current = state;
            return new End(this);
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }

        private sealed class End(ScopeLogger owner) : IDisposable
        {
            public void Dispose() => owner.Current = null;
        }
    }
}
