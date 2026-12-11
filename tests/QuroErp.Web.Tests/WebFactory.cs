using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Companies;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.UserProfiles;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.Inventory;
using QuroErp.Web.Mm.Warehouses;

namespace QuroErp.Web.Tests;

/// <summary>
/// Web 호스트를 메모리에서 띄운다. Api 대신 가짜 응답(ApiResponse)을 돌려주는 HttpMessageHandler를 쓴다.
/// </summary>
public sealed partial class WebFactory : WebApplicationFactory<Program>
{
    /// <summary>인증 API가 돌려줄 응답. 기본은 로그인 실패(401 ProblemDetails, AUTH-002).</summary>
    public Func<HttpResponseMessage> ApiResponse { get; set; } = () => new HttpResponseMessage(HttpStatusCode.Unauthorized)
    {
        Content = new StringContent("""{"status":401,"code":"AUTH-002"}""", null, "application/problem+json"),
    };

    /// <summary>Login screen settings returned by GET api/auth/login-options. Null: that request also gets <see cref="ApiResponse"/>.</summary>
    public LoginOptionsResponse? LoginOptions { get; set; }

    /// <summary>Paths of the auth API requests the Web host sent, in order.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> AuthRequests { get; } = new();

    /// <summary>Auth API requests with their bearer token and JSON body, in order.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<(string Path, string? Bearer, string Body)> AuthCalls { get; } = new();

    /// <summary>Response for one auth API path (e.g. auto-login, logout). Null: the request gets <see cref="ApiResponse"/>.</summary>
    public Func<string, HttpResponseMessage?> AuthRouteResponse { get; set; } = _ => null;

    /// <summary>Response of business APIs (company, inventory setting, codes, localization, items) by request. Default: 404 without body.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage> BusinessApiResponse { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting(WebAuthentication.ApiBaseUrlKey, "http://api.test");
        builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient<AuthApiClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeApiHandler(this));
            services.AddHttpClient<CompanyApiClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeBusinessApiHandler(this));
            services.AddHttpClient<BusinessPlaceApiClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeBusinessApiHandler(this));
            services.AddHttpClient<InventorySettingApiClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeBusinessApiHandler(this));
            services.AddHttpClient<AuthSettingApiClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeBusinessApiHandler(this));
            services.AddHttpClient<CodeApiClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeBusinessApiHandler(this));
            services.AddHttpClient<LocalizationApiClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeBusinessApiHandler(this));
            services.AddHttpClient<ItemApiClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeBusinessApiHandler(this));
            services.AddHttpClient<WarehouseApiClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeBusinessApiHandler(this));
            services.AddHttpClient<UserProfileApiClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeBusinessApiHandler(this));
            // GET api/auth/screen-access is answered like a business API, so each test decides the screen's write access
            services.AddHttpClient<ScreenAccessApiClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeBusinessApiHandler(this));
        });
    }

    /// <summary>쿠키를 유지하고 리디렉션을 따라가지 않는 클라이언트.</summary>
    /// <param name="environment">호스트 환경. 운영(Production)은 오류 처리 미들웨어가 다르다.</param>
    public HttpClient CreateBrowser(string environment = "Development")
    {
        var options = new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true };
        return environment == "Development"
            ? CreateClient(options)
            : WithWebHostBuilder(b => b.UseEnvironment(environment)).CreateClient(options);
    }

    /// <summary>폼의 위조 방지 토큰 값.</summary>
    public static string AntiforgeryToken(string html) =>
        AntiforgeryPattern().Match(html) is { Success: true } m
            ? WebUtility.HtmlDecode(m.Groups[1].Value)
            : throw new InvalidOperationException("위조 방지 토큰이 없다.");

    [GeneratedRegex(@"<input[^>]*name=""__RequestVerificationToken""[^>]*value=""([^""]+)""")]
    private static partial Regex AntiforgeryPattern();

    private sealed class FakeApiHandler(WebFactory factory) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            factory.AuthRequests.Enqueue(path);
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            factory.AuthCalls.Enqueue((path, request.Headers.Authorization?.Parameter, body));
            if (path.EndsWith(AuthRoutes.LoginOptions, StringComparison.Ordinal) && factory.LoginOptions is { } options)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = System.Net.Http.Json.JsonContent.Create(options) };
            }
            return factory.AuthRouteResponse(path) ?? factory.ApiResponse();
        }
    }

    private sealed class FakeBusinessApiHandler(WebFactory factory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(factory.BusinessApiResponse(request));
    }
}
