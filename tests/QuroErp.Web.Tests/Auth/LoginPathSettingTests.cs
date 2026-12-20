using System.Net;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Web.Auth;
using QuroErp.Web.Components.Layout;

namespace QuroErp.Web.Tests.Auth;

/// <summary>
/// Start setting Auth:LoginPath of the Web host (BC-BR-020, login.md "상위 에디션 확장 지점", TASK-CORE-125):
/// every way to the login screen uses it, and only a same-site path starts the host.
/// </summary>
public class LoginPathSettingTests(WebFactory factory) : IClassFixture<WebFactory>
{
    private const string HostLoginPath = "/ee/sign-in";
    private const string TokenCookie = AutoLoginCookie.Name + "=";

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public void Validate_NoSetting_IsCommunitysLoginScreen()
    {
        WebLoginPath.Validate(null).Should().Be("/bc/login");
        WebLoginPath.Validate("").Should().Be("/bc/login");
        new WebLoginPath(" ").Value.Should().Be(WebAuthentication.LoginPath);
    }

    [Theory, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    [InlineData("/ee/sign-in")]
    [InlineData("/bc/login")]
    [InlineData("/login")]
    public void Validate_SameSitePath_IsKept(string path)
    {
        WebLoginPath.Validate(path).Should().Be(path);
    }

    [Theory, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    [InlineData("ee/sign-in")]
    [InlineData("https://evil.example/login")]
    [InlineData("//evil.example/login")]
    [InlineData("/\\evil.example/login")]
    [InlineData("/ee/sign-in?x=1")]
    [InlineData("/ee/sign-in#top")]
    [InlineData("/ee/sign in")]
    public void Validate_NotASameSitePath_Throws(string path)
    {
        var act = () => WebLoginPath.Validate(path);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Auth:LoginPath*");
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public void Start_WrongSetting_StopsTheHost()
    {
        using var host = factory.WithWebHostBuilder(b => b.UseSetting(WebLoginPath.ConfigurationKey, "https://evil.example/login"));

        var act = () => host.CreateClient();

        act.Should().Throw<Exception>().Where(e => e.ToString().Contains(WebLoginPath.ConfigurationKey));
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task DefaultSetting_ScreenNeedingASignIn_GoesToCommunitysLoginScreen()
    {
        using var response = await factory.CreateBrowser().GetAsync("/bc/company");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.AbsolutePath.Should().Be("/bc/login");
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task HostSetting_ScreenNeedingASignIn_GoesToTheHostsLoginScreen()
    {
        using var host = Host();

        using var response = await Browser(host).GetAsync("/bc/company");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.AbsolutePath.Should().Be(HostLoginPath);
        response.Headers.Location.Query.Should().Contain("ReturnUrl=%2Fbc%2Fcompany");
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task HostSetting_SessionEnded_GoesToTheHostsLoginScreenWithAuth006()
    {
        using var host = Host();
        using var request = new HttpRequestMessage(HttpMethod.Get, WebAuthentication.SessionExpiredPath + "?returnUrl=%2Fbc%2Fitem");
        request.Headers.Add("Accept", "text/html");

        using var response = await Browser(host).SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.Should().Be(HostLoginPath + "?reason=AUTH-006&ReturnUrl=%2Fbc%2Fitem");
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task HostSetting_AutoLoginRejected_GoesToTheHostsLoginScreenWithAuth007()
    {
        factory.AuthRouteResponse = path => path.EndsWith(AuthRoutes.AutoLogin, StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("""{"status":401,"code":"AUTH-007"}""", null, "application/problem+json"),
            }
            : null;
        try
        {
            using var host = Host();
            using var request = new HttpRequestMessage(HttpMethod.Get, "/bc/item");
            request.Headers.Add("Accept", "text/html");
            request.Headers.Add("Cookie", TokenCookie + "revoked");

            using var response = await Browser(host).SendAsync(request);

            response.StatusCode.Should().Be(HttpStatusCode.Redirect);
            response.Headers.Location!.OriginalString.Should().Be(HostLoginPath + "?reason=AUTH-007&ReturnUrl=%2Fbc%2Fitem");
        }
        finally
        {
            factory.AuthRouteResponse = _ => null;
        }
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public async Task HostSetting_Logout_GoesToTheHostsLoginScreen()
    {
        using var host = Host();
        var browser = Browser(host);
        // The Community screen still serves the antiforgery token; only the redirects follow the setting
        var token = WebFactory.AntiforgeryToken(await browser.GetStringAsync(WebAuthentication.LoginPath));

        using var response = await browser.PostAsync(WebAuthentication.LogoutPath, new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.Should().Be(HostLoginPath);
    }

    [Fact, Trait("Id", "BC-UT-020"), Trait("Rule", "BC-BR-020")]
    public void RedirectToLogin_GoesToTheConfiguredLoginScreen()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton(new WebLoginPath(HostLoginPath));
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/bc/item?id=3");

        context.Render<RedirectToLogin>();

        navigation.Uri.Should().Be("http://localhost" + HostLoginPath + "?ReturnUrl=%2Fbc%2Fitem%3Fid%3D3");
    }

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(b => b.UseSetting(WebLoginPath.ConfigurationKey, HostLoginPath));

    private static HttpClient Browser(WebApplicationFactory<Program> host) => host.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = true,
        BaseAddress = new Uri("https://localhost"),
    });
}
