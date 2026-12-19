using System.ComponentModel;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using QuroErp.Api.Common.Auth;
using QuroErp.Api.Mcp;
using QuroErp.Application.Common.Auth;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Mcp;

/// <summary>
/// The /mcp endpoint (TASK-CORE-139): REST authentication before MCP work, initialize and tools/list over Streamable HTTP,
/// client_type AI and the per-minute limit (BC-BR-694, BC-BR-696).
/// </summary>
public class McpEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string ProtocolVersion = "2025-06-18";

    [Fact, Trait("Id", "BC-UT-696"), Trait("Rule", "BC-BR-696")]
    public async Task NoToken_Is401Auth006()
    {
        using var response = await factory.CreateClient().SendAsync(Rpc("initialize", InitializeParams));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be(AuthCodes.SessionExpired);
    }

    [Fact, Trait("Id", "BC-UT-696"), Trait("Rule", "BC-BR-696")]
    public async Task WrongApiKeyOrToken_Is401Auth006()
    {
        var keyClient = factory.CreateClient();
        keyClient.DefaultRequestHeaders.Add(AuthRoutes.ApiKeyHeader, ApiFactory.RevokedApiKey);
        var tokenClient = factory.CreateClient();
        tokenClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-token");

        using var byKey = await keyClient.SendAsync(Rpc("initialize", InitializeParams));
        using var byToken = await tokenClient.SendAsync(Rpc("initialize", InitializeParams));

        byKey.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        byToken.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await byToken.ReadProblemAsync()).GetProperty("code").GetString().Should().Be(AuthCodes.SessionExpired);
    }

    [Fact, Trait("Id", "BC-UT-696"), Trait("Rule", "BC-BR-696")]
    public async Task PasswordChangePending_IsRefusedLikeTheRestApi()
    {
        var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, ApiFactory.NewUserId, ApiFactory.Password));
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken);

        using var response = await client.SendAsync(Rpc("initialize", InitializeParams));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be(AuthCodes.PasswordChangeRequired);
    }

    [Fact, Trait("Id", "BC-UT-691"), Trait("Rule", "BC-BR-691")]
    public async Task Jwt_InitializeAndToolsList_Succeed()
    {
        var client = await factory.AdminAsync();

        var initialize = await CallAsync(client, "initialize", InitializeParams);
        var tools = await CallAsync(client, "tools/list", new { });

        initialize.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString().Should().NotBeNullOrEmpty();
        initialize.GetProperty("result").GetProperty("capabilities").TryGetProperty("tools", out _).Should().BeTrue();
        tools.GetProperty("result").GetProperty("tools").ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact, Trait("Id", "BC-UT-691"), Trait("Rule", "BC-BR-691")]
    public async Task ApiKey_InitializeAndToolsList_Succeed()
    {
        using var probe = WithProbe(factory);
        var client = KeyClient(probe);

        var initialize = await CallAsync(client, "initialize", InitializeParams);
        var tools = await CallAsync(client, "tools/list", new { });

        initialize.TryGetProperty("result", out _).Should().BeTrue();
        tools.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Select(t => t.GetProperty("name").GetString()).Should().Contain(McpProbeTools.ClientTypeTool);
    }

    [Theory, Trait("Id", "BC-UT-694"), Trait("Rule", "BC-BR-694")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClientTypeHeaderWeb_McpRequestIsStillAi(bool apiKey)
    {
        using var probe = WithProbe(factory);
        var client = apiKey ? KeyClient(probe) : await UserClientAsync(probe);
        client.DefaultRequestHeaders.Add(AuthRoutes.ClientTypeHeader, ClientTypes.Web);

        var result = await CallAsync(client, "tools/call", new { name = McpProbeTools.ClientTypeTool, arguments = new { } });

        result.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString().Should().Be(ClientTypes.Ai);
    }

    [Fact, Trait("Id", "BC-UT-694"), Trait("Rule", "BC-BR-694")]
    public void LogScope_OnMcp_IsAiWhateverTheHeaderAndClaim()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = McpOptions.Path;
        context.Request.Headers[AuthRoutes.ClientTypeHeader] = ClientTypes.Web;
        context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(AuthClaims.ClientType, ClientTypes.Interface)], "Bearer"));

        UsageLogScopeMiddleware.Properties(context, new CommunityEditionInfo(), new NoLicenseStateProvider())
            [UsageLogScopeMiddleware.ClientTypeProperty].Should().Be(ClientTypes.Ai);
    }

    [Fact, Trait("Id", "BC-UT-696"), Trait("Rule", "BC-BR-696")]
    public async Task OverThePerMinuteLimit_Is429BcE691_PerCaller()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("Mcp:PermitPerMinute", "2"));
        var key = KeyClient(limited);
        var user = await UserClientAsync(limited);

        (await key.SendAsync(Rpc("initialize", InitializeParams))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await key.SendAsync(Rpc("initialize", InitializeParams))).StatusCode.Should().Be(HttpStatusCode.OK);
        using var third = await key.SendAsync(Rpc("initialize", InitializeParams));
        using var otherCaller = await user.SendAsync(Rpc("initialize", InitializeParams));

        third.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        var problem = await third.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be(McpOptions.TooManyRequestsCode);
        problem.GetProperty("status").GetInt32().Should().Be(429);
        otherCaller.StatusCode.Should().Be(HttpStatusCode.OK, "each user or API key has its own count");
    }

    [Fact, Trait("Id", "BC-UT-696"), Trait("Rule", "BC-BR-696")]
    public async Task OverTheLimit_MessageInTheRequestLanguage()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("Mcp:PermitPerMinute", "1"));
        var key = KeyClient(limited);
        key.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        (await key.SendAsync(Rpc("initialize", InitializeParams))).StatusCode.Should().Be(HttpStatusCode.OK);
        using var second = await key.SendAsync(Rpc("initialize", InitializeParams));

        (await second.ReadProblemAsync()).GetProperty("detail").GetString().Should().Be("Too many MCP requests. Please try again in a minute.");
    }

    [Fact, Trait("Id", "BC-UT-696"), Trait("Rule", "BC-BR-696")]
    public async Task McpLimit_DoesNotCountAgainstTheAuthLimit()
    {
        using var limited = factory.WithWebHostBuilder(b => b
            .UseSetting("Mcp:PermitPerMinute", "1")
            .UseSetting(AuthenticationSetup.RateLimitPerMinuteKey, "1"));
        var key = KeyClient(limited);

        (await key.SendAsync(Rpc("initialize", InitializeParams))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await key.SendAsync(Rpc("initialize", InitializeParams))).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        using var login = await limited.CreateClient().PostAsJsonAsync(
            AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, ApiFactory.UserId, ApiFactory.Password));

        login.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact, Trait("Id", "BC-UT-691"), Trait("Rule", "BC-BR-691")]
    public async Task Disabled_Is404()
    {
        using var disabled = factory.WithWebHostBuilder(b => b.UseSetting("Mcp:Enabled", "false"));

        using var response = await KeyClient(disabled).SendAsync(Rpc("initialize", InitializeParams));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static readonly object InitializeParams = new
    {
        protocolVersion = ProtocolVersion,
        capabilities = new { },
        clientInfo = new { name = "test-client", version = "1.0" },
    };

    private static Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> WithProbe(ApiFactory factory) =>
        factory.WithWebHostBuilder(b => b.ConfigureTestServices(services => services.AddMcpServer().WithTools<McpProbeTools>()));

    /// <summary>A caller with the test API key (role manager, its own company).</summary>
    private static HttpClient KeyClient(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(AuthRoutes.ApiKeyHeader, ApiFactory.ApiKey);
        return client;
    }

    /// <summary>The admin user signed in on <paramref name="host"/> (JWT).</summary>
    private static async Task<HttpClient> UserClientAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        using var login = await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, ApiFactory.UserId, ApiFactory.Password));
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken);
        return client;
    }

    private static HttpRequestMessage Rpc(string method, object parameters)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, McpOptions.Path)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params = parameters }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", ProtocolVersion);
        return request;
    }

    /// <summary>Sends one JSON-RPC request and reads the response, as JSON or as the data line of an event stream.</summary>
    private static async Task<JsonElement> CallAsync(HttpClient client, string method, object parameters)
    {
        using var response = await client.SendAsync(Rpc(method, parameters));
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        var json = response.Content.Headers.ContentType?.MediaType == "text/event-stream"
            ? body.Split('\n').Select(l => l.TrimEnd('\r')).Last(l => l.StartsWith("data:", StringComparison.Ordinal))["data:".Length..]
            : body;
        return JsonDocument.Parse(json).RootElement.Clone();
    }
}

/// <summary>Test-only tool: answers the client type the request is logged with.</summary>
[McpServerToolType]
public sealed class McpProbeTools
{
    public const string ClientTypeTool = "probe_client_type";

    [McpServerTool(Name = ClientTypeTool), Description("Client type of this request.")]
    public static string ClientType(IHttpContextAccessor accessor) => ClientTypeResolver.Resolve(accessor.HttpContext!);
}
