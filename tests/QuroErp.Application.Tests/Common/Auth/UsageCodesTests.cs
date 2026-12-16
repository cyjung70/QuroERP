using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Application.Tests.Common.Auth;

/// <summary>
/// Edition, license state and client type on the token, the login response and the login log
/// (BC-BR-018, BC-BR-019, login.md "에디션·클라이언트 구분 코드", TASK-CORE-124).
/// </summary>
public class UsageCodesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly AuthClient Client = new("10.0.0.5", "Mozilla/5.0");

    private readonly FakeUnitOfWorkFactory _unitOfWork = new();
    private readonly FakeAppUserRepository _users = new();
    private readonly FakeUserLoginLogRepository _logs = new();
    private readonly FakeAutoLoginTokenRepository _autoLoginTokens = new();
    private readonly FakeAccessTokenIssuer _tokens = new();
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly FakeAuthSettingRepository _settings = new() { Setting = new AuthSetting { AutoLoginEnabled = true } };

    public UsageCodesTests()
    {
        _clock.SetLocalTimeZone(TimeZoneInfo.Utc);
        _users.Users.Add(new AppUser
        {
            CompanyId = 1,
            CompanyCode = "MAIN",
            CompanyName = "Quro Test Co.",
            Id = 7,
            UserId = "kim",
            PasswordHash = "hash:secret",
            RoleCode = "admin",
            ValidFlag = "Y",
        });
    }

    private LoginService Service(IEditionInfo edition, ILicenseStateProvider license) =>
        new(_users, _logs, _settings, _autoLoginTokens, new FakePasswordHistoryRepository(), new FakePasswordHashService(),
            _tokens, _unitOfWork, _clock, new BusinessClock(_clock, () => "UTC"), edition, license, []);

    private LoginService Community => Service(new CommunityEditionInfo(), new NoLicenseStateProvider());

    private static LoginRequest Request(string password = "secret", string? clientType = null, bool autoLogin = false) =>
        new("MAIN", "kim", password, autoLogin, null, clientType);

    [Fact, Trait("Id", "BC-UT-018"), Trait("Rule", "BC-BR-018")]
    public async Task Login_RequestSendsEditionAndLicenseState_TheyAreIgnored()
    {
        // The login body has no edition or license state: a sent value is dropped when the JSON is read
        var request = JsonSerializer.Deserialize<LoginRequest>(
            """{"companyCode":"MAIN","loginId":"kim","password":"secret","edition":"ENTERPRISE","licenseState":"VALID","license_state":"VALID"}""",
            JsonSerializerOptions.Web)!;

        var response = await Community.LoginAsync(request, Client, CancellationToken.None);

        response.Edition.Should().Be(Editions.Community);
        response.LicenseState.Should().Be(LicenseStates.None);
        _tokens.Usages.Single().Should().Be(new UsageCodes(Editions.Community, LicenseStates.None, ClientTypes.Web));
        _logs.Logs.Single().Should().BeEquivalentTo(new { Edition = Editions.Community, LicenseState = LicenseStates.None, ClientType = ClientTypes.Web });
    }

    [Theory, Trait("Id", "BC-UT-018"), Trait("Rule", "BC-BR-018")]
    [InlineData(null, ClientTypes.Web)]
    [InlineData("", ClientTypes.Web)]
    [InlineData("MOBILE", ClientTypes.Web)]
    [InlineData("ai", ClientTypes.Ai)]
    [InlineData(" INTERFACE ", ClientTypes.Interface)]
    [InlineData("API", ClientTypes.Api)]
    public async Task Login_ClientType_KnownValueOrWeb(string? sent, string expected)
    {
        await Community.LoginAsync(Request(clientType: sent), Client, CancellationToken.None);

        _tokens.Usages.Single().ClientType.Should().Be(expected);
        _logs.Logs.Single().ClientType.Should().Be(expected);
    }

    [Fact, Trait("Id", "BC-UT-018"), Trait("Rule", "BC-BR-018")]
    public void ClientTypes_ApiKeyCallerWithoutAValue_IsApi()
    {
        ClientTypes.Resolve(null, apiKeyCaller: true).Should().Be(ClientTypes.Api);
        ClientTypes.Resolve("unknown", apiKeyCaller: true).Should().Be(ClientTypes.Api);
        ClientTypes.Resolve("AI", apiKeyCaller: true).Should().Be(ClientTypes.Ai);
        ClientTypes.Resolve(null).Should().Be(ClientTypes.Web);
    }

    [Fact, Trait("Id", "BC-UT-018"), Trait("Rule", "BC-BR-018")]
    public async Task Login_AnotherEditionRegistered_UsesItsValues()
    {
        var response = await Service(new FakeEditionInfo(), new FakeLicenseStateProvider()).LoginAsync(
            Request(clientType: ClientTypes.Ai), Client, CancellationToken.None);

        response.Edition.Should().Be(Editions.Enterprise);
        response.LicenseState.Should().Be(LicenseStates.Valid);
        _tokens.Usages.Single().Should().Be(new UsageCodes(Editions.Enterprise, LicenseStates.Valid, ClientTypes.Ai));
        _logs.Logs.Single().Should().Be(new UserLoginLog(
            Now, 7, "kim", "10.0.0.5", true, LoginEvents.LoginOk, null, "Mozilla/5.0", Editions.Enterprise, LicenseStates.Valid, ClientTypes.Ai));
    }

    [Fact, Trait("Id", "BC-UT-019"), Trait("Rule", "BC-BR-019")]
    public async Task EveryLoginLog_CarriesTheThreeCodes()
    {
        var service = Service(new FakeEditionInfo(), new FakeLicenseStateProvider());
        var interfaceClient = Client with { ClientType = ClientTypes.Interface };

        await FluentActions.Awaiting(() => service.LoginAsync(Request("wrong"), Client, CancellationToken.None))
            .Should().ThrowAsync<AuthException>();
        var signedIn = await service.LoginAsync(Request(autoLogin: true), Client, CancellationToken.None);
        await service.AutoLoginAsync(new AutoLoginRequest(signedIn.AutoLoginToken), interfaceClient, CancellationToken.None);
        await service.LogoutAsync(7, 1, new LogoutRequest(null), interfaceClient, CancellationToken.None);

        _logs.Logs.Select(l => (l.EventType, l.Edition, l.LicenseState, l.ClientType)).Should().Equal(
            (LoginEvents.LoginFail, Editions.Enterprise, LicenseStates.Valid, ClientTypes.Web),
            (LoginEvents.LoginOk, Editions.Enterprise, LicenseStates.Valid, ClientTypes.Web),
            (LoginEvents.AutoLogin, Editions.Enterprise, LicenseStates.Valid, ClientTypes.Interface),
            (LoginEvents.Logout, Editions.Enterprise, LicenseStates.Valid, ClientTypes.Interface));
    }

    [Fact, Trait("Id", "BC-UT-019"), Trait("Rule", "BC-BR-019")]
    public async Task Refresh_BuildsTheCodesAgainWithTheValuesOfThatTime()
    {
        var license = new FakeLicenseStateProvider(LicenseStates.Valid);
        var service = Service(new FakeEditionInfo(), license);
        await service.LoginAsync(Request(), Client, CancellationToken.None);
        license.LicenseState = LicenseStates.Expired;

        var refreshed = await service.RefreshAsync(7, 0, 1, ClientTypes.Ai, CancellationToken.None);

        refreshed!.LicenseState.Should().Be(LicenseStates.Expired);
        _tokens.Usages.Last().Should().Be(new UsageCodes(Editions.Enterprise, LicenseStates.Expired, ClientTypes.Ai));
    }

    [Fact, Trait("Id", "BC-UT-019"), Trait("Rule", "BC-BR-019")]
    public async Task ChangePassword_NewTokenCarriesTheCodes()
    {
        var response = await Service(new FakeEditionInfo(), new FakeLicenseStateProvider()).ChangePasswordAsync(
            7, 1, new ChangePasswordRequest("secret", "Brand-New-Pass-9"), ClientTypes.Web, CancellationToken.None);

        response.Edition.Should().Be(Editions.Enterprise);
        _tokens.Usages.Single().Should().Be(new UsageCodes(Editions.Enterprise, LicenseStates.Valid, ClientTypes.Web));
    }
}
