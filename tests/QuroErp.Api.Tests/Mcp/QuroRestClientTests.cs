using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using QuroErp.Api.Mcp;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Mcp;

/// <summary>
/// The REST client of the MCP tools (TASK-CORE-139): forwarded headers, X-Client-Type AI, GET only, and the mapping of
/// REST answers to tool results (mcp-server.md 3장 "오류", BC-BR-691~694), plus the row cap (BC-BR-695).
/// </summary>
public class QuroRestClientTests
{
    [Fact, Trait("Id", "BC-UT-694"), Trait("Rule", "BC-BR-694")]
    public async Task ForwardsAuthHeadersAndLanguage_AddsClientTypeAi_UsesGet()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{"name":"A"}""");
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = "Bearer token-1";
        context.Request.Headers[AuthRoutes.ApiKeyHeader] = "key-1";
        context.Request.Headers.AcceptLanguage = "en";
        context.Request.Headers[AuthRoutes.ClientTypeHeader] = ClientTypes.Web;

        var result = await Client(handler, context).GetAsync<JsonElement>("/api/bc/items?query=A", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.GetProperty("name").GetString().Should().Be("A");
        var sent = handler.Requests.Single();
        sent.Method.Should().Be(HttpMethod.Get);
        sent.RequestUri.Should().Be(new Uri("http://rest.test/api/bc/items?query=A"));
        sent.Headers.GetValues("Authorization").Should().Equal("Bearer token-1");
        sent.Headers.GetValues(AuthRoutes.ApiKeyHeader).Should().Equal("key-1");
        sent.Headers.GetValues("Accept-Language").Should().Equal("en");
        sent.Headers.GetValues(AuthRoutes.ClientTypeHeader).Should().Equal(ClientTypes.Ai);
    }

    [Fact, Trait("Id", "BC-UT-692"), Trait("Rule", "BC-BR-692")]
    public async Task AbsolutePath_IsRefused_SoCredentialsNeverLeaveTheHost()
    {
        var client = Client(new StubHandler(HttpStatusCode.OK, "{}"), new DefaultHttpContext());

        var absolute = () => client.GetAsync<JsonElement>("https://evil.test/api", CancellationToken.None);
        var protocolRelative = () => client.GetAsync<JsonElement>("//evil.test/api", CancellationToken.None);

        await absolute.Should().ThrowAsync<ArgumentException>();
        await protocolRelative.Should().ThrowAsync<ArgumentException>();
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task Forbidden_IsCommonE007WithoutData()
    {
        var result = await Client(new StubHandler(HttpStatusCode.Forbidden, """{"code":"Common-E-007","detail":"secret detail"}"""),
            new DefaultHttpContext()).GetAsync<JsonElement>("/api/mm/purchase-orders", CancellationToken.None);

        result.Error.Should().BeEquivalentTo(new McpToolError("Common-E-007", "msg:Common-E-007"));
        result.Value.ValueKind.Should().Be(JsonValueKind.Undefined);
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public async Task NotFound_IsNotFoundAndNoError()
    {
        var result = await Client(new StubHandler(HttpStatusCode.NotFound, """{"code":"Common-E-006"}"""), new DefaultHttpContext())
            .GetAsync<JsonElement>("/api/bc/items/9", CancellationToken.None);

        result.IsNotFound.Should().BeTrue();
        result.Error.Should().BeNull();
    }

    [Fact, Trait("Id", "BC-UT-691"), Trait("Rule", "BC-BR-691")]
    public async Task BadRequest_KeepsCodeMessageAndErrors()
    {
        var body = """{"status":400,"code":"BC-E-100","detail":"Bad value","errors":[{"row":0,"field":"itemCode","code":"X"}]}""";

        var result = await Client(new StubHandler(HttpStatusCode.BadRequest, body), new DefaultHttpContext())
            .GetAsync<JsonElement>("/api/bc/items", CancellationToken.None);

        result.Error!.Code.Should().Be("BC-E-100");
        result.Error.Message.Should().Be("Bad value");
        result.Error.Errors!.Value[0].GetProperty("field").GetString().Should().Be("itemCode");
    }

    [Theory, Trait("Id", "BC-UT-691"), Trait("Rule", "BC-BR-691")]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task ServerError_IsCommonE001WithoutInternals(HttpStatusCode status)
    {
        var result = await Client(new StubHandler(status, """{"detail":"stack trace"}"""), new DefaultHttpContext())
            .GetAsync<JsonElement>("/api/bc/items", CancellationToken.None);

        result.Error.Should().BeEquivalentTo(new McpToolError("Common-E-001", "msg:Common-E-001"));
    }

    [Fact, Trait("Id", "BC-UT-691"), Trait("Rule", "BC-BR-691")]
    public async Task TimeOut_IsCommonE001()
    {
        var result = await Client(new StubHandler(timeOut: true), new DefaultHttpContext())
            .GetAsync<JsonElement>("/api/bc/items", CancellationToken.None);

        result.Error!.Code.Should().Be("Common-E-001");
    }

    [Fact, Trait("Id", "BC-UT-696"), Trait("Rule", "BC-BR-696")]
    public async Task Unauthorized_IsAuth006()
    {
        var result = await Client(new StubHandler(HttpStatusCode.Unauthorized, "{}"), new DefaultHttpContext())
            .GetAsync<JsonElement>("/api/bc/items", CancellationToken.None);

        result.Error!.Code.Should().Be(AuthCodes.SessionExpired);
    }

    [Theory, Trait("Id", "BC-UT-695"), Trait("Rule", "BC-BR-695")]
    [InlineData(null, 50)]
    [InlineData(0, 50)]
    [InlineData(-3, 50)]
    [InlineData(10, 10)]
    [InlineData(200, 200)]
    [InlineData(500, 200)]
    public void RowLimit_DefaultFiftyMaxTwoHundred(int? limit, int expected)
    {
        new McpRowLimit(Options.Create(new McpOptions())).Resolve(limit).Should().Be(expected);
    }

    [Fact, Trait("Id", "BC-UT-695"), Trait("Rule", "BC-BR-695")]
    public void RowLimit_Limit500_CutsTo200AndTruncated()
    {
        var result = new McpRowLimit(Options.Create(new McpOptions())).Take(Enumerable.Range(1, 300), 500);

        result.Items.Should().HaveCount(200).And.StartWith(1).And.EndWith(200);
        result.Truncated.Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-695"), Trait("Rule", "BC-BR-695")]
    public void RowLimit_FewerRowsThanLimit_NotTruncated_SettingsChangeTheCap()
    {
        var limit = new McpRowLimit(Options.Create(new McpOptions { DefaultLimit = 5, MaxLimit = 8 }));

        limit.Take(Enumerable.Range(1, 5), null).Truncated.Should().BeFalse();
        var cut = limit.Take(Enumerable.Range(1, 6), null);
        cut.Items.Should().Equal(Enumerable.Range(1, 5));
        cut.Truncated.Should().BeTrue();
        limit.Resolve(100).Should().Be(8);
    }

    [Fact, Trait("Id", "BC-UT-693"), Trait("Rule", "BC-BR-693")]
    public void ToolError_IsErrorResultWithCodeAndNoData()
    {
        var result = McpToolResults.Error(new McpToolError("Common-E-007", "No permission"));

        result.IsError.Should().BeTrue();
        result.StructuredContent!.Value.GetProperty("code").GetString().Should().Be("Common-E-007");
        result.StructuredContent.Value.TryGetProperty("items", out _).Should().BeFalse();
    }

    private static QuroRestClient Client(StubHandler handler, HttpContext context) =>
        new(new StubFactory(handler), new HttpContextAccessor { HttpContext = context }, new StubServer(), new KeyLocalizer());

    private sealed class StubHandler(HttpStatusCode status = HttpStatusCode.OK, string body = "{}", bool timeOut = false) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (timeOut)
            {
                throw new TaskCanceledException("time-out");
            }
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/problem+json"),
            });
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            name.Should().Be(McpOptions.RestClientName);
            return new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("http://rest.test") };
        }
    }

    private sealed class StubServer : IServer
    {
        public IFeatureCollection Features { get; } = new FeatureCollection();

        public void Dispose()
        {
        }

        public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken) where TContext : notnull =>
            Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>Answers "msg:{key}" so the tests see which resource key was used.</summary>
    private sealed class KeyLocalizer : IStringLocalizer<ApiResource>
    {
        public LocalizedString this[string name] => new(name, "msg:" + name);

        public LocalizedString this[string name, params object[] arguments] =>
            new(name, string.Format(CultureInfo.InvariantCulture, "msg:" + name, arguments));

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}

/// <summary>The REST client and the row cap are registered by AddQuroMcp, with the settings bound (mcp-server.md 6장).</summary>
public class McpSetupTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "BC-UT-695"), Trait("Rule", "BC-BR-695")]
    public void Settings_DefaultsAndRegistrations()
    {
        using var scope = factory.Services.CreateScope();

        var options = scope.ServiceProvider.GetRequiredService<IOptions<McpOptions>>().Value;
        options.Should().BeEquivalentTo(new { Enabled = true, DefaultLimit = 50, MaxLimit = 200, PermitPerMinute = 60 });
        scope.ServiceProvider.GetRequiredService<IQuroRestClient>().Should().BeOfType<QuroRestClient>();
        scope.ServiceProvider.GetRequiredService<McpRowLimit>().Resolve(500).Should().Be(200);
    }
}
