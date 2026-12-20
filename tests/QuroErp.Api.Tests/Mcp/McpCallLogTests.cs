using System.ComponentModel;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using QuroErp.Api.Common.Auth;
using QuroErp.Api.Common.McpLogs;
using QuroErp.Api.Mcp;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Common.Mcp;

namespace QuroErp.Api.Tests.Mcp;

/// <summary>
/// The MCP tool call log (TASK-CORE-145, BC-BR-697): the call filter leaves one McpToolCall log event and one sys_mcp_call_log
/// row per tool call, for a success and a tool error, with client_type AI, the caller and the company of the token or API key,
/// and never an argument value or response data. A row that cannot be saved does not change the tool result.
/// </summary>
public sealed class McpCallLogTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string ProtocolVersion = "2025-06-18";

    [Fact, Trait("Id", "BC-UT-697"), Trait("Rule", "BC-BR-697")]
    public async Task Success_IsOneRowAndOneEvent_WithTheCallerCompanyRowsAndTruncated()
    {
        using var host = WithProbe();
        var client = await UserClientAsync(host);

        var (rows, events) = await CallAndCollectAsync(client, McpLogProbeTools.ListTool, new { secret = McpLogProbeTools.Secret });

        var (log, company) = rows.Should().ContainSingle().Subject;
        company.Should().Be(ApiFactory.CompanyId);
        log.Should().BeEquivalentTo(new
        {
            AppUserId = (long?)7,
            ApiClientId = (long?)null,
            ToolName = McpLogProbeTools.ListTool,
            ClientType = ClientTypes.Ai,
            Edition = Editions.Community,
            LicenseState = LicenseStates.None,
            RowCount = 3,
            Truncated = true,
            ResultCode = (string?)null,
        });
        log.DurationMs.Should().BeGreaterThanOrEqualTo(0);

        var e = events.Should().ContainSingle().Subject;
        e.Level.Should().Be(LogLevel.Information);
        e[UsageLogScopeMiddleware.ClientTypeProperty].Should().Be(ClientTypes.Ai);
        e[UsageLogScopeMiddleware.EditionProperty].Should().Be(Editions.Community);
        e[UsageLogScopeMiddleware.LicenseStateProperty].Should().Be(LicenseStates.None);
        e[McpCallLogWriter.AppUserIdProperty].Should().Be(7L);
        e[McpCallLogWriter.ApiClientIdProperty].Should().BeNull();
        e[McpCallLogWriter.CompanyIdProperty].Should().Be(ApiFactory.CompanyId);
        e[McpCallLogWriter.ToolNameProperty].Should().Be(McpLogProbeTools.ListTool);
        e[McpCallLogWriter.RowCountProperty].Should().Be(3);
        e[McpCallLogWriter.TruncatedProperty].Should().Be(true);
        e[McpCallLogWriter.DurationMsProperty].Should().Be(log.DurationMs);
        e[McpCallLogWriter.ResultCodeProperty].Should().BeNull();
    }

    [Fact, Trait("Id", "BC-UT-697"), Trait("Rule", "BC-BR-697")]
    public async Task ToolError_IsOneRowWithTheErrorCode_ApiKeyCallerInTheKeyCompany()
    {
        using var host = WithProbe();
        var client = KeyClient(host);

        var (rows, events) = await CallAndCollectAsync(client, McpLogProbeTools.ErrorTool, new { secret = McpLogProbeTools.Secret });

        var (log, company) = rows.Should().ContainSingle().Subject;
        company.Should().Be(ApiFactory.ApiKeyCompanyId);
        (log.AppUserId, log.ApiClientId, log.RowCount, log.Truncated, log.ResultCode, log.ClientType)
            .Should().Be(((long?)null, (long?)ApiFactory.ApiKeyClientId, 0, false, (string?)ProblemCodes.Forbidden, ClientTypes.Ai));
        var e = events.Should().ContainSingle().Subject;
        e[McpCallLogWriter.ResultCodeProperty].Should().Be(ProblemCodes.Forbidden);
        e[McpCallLogWriter.ApiClientIdProperty].Should().Be(ApiFactory.ApiKeyClientId);
        e[McpCallLogWriter.AppUserIdProperty].Should().BeNull();
        e[McpCallLogWriter.CompanyIdProperty].Should().Be(ApiFactory.ApiKeyCompanyId);
    }

    [Fact, Trait("Id", "BC-UT-697"), Trait("Rule", "BC-BR-697")]
    public async Task SingleItemAndThrowingTool_CountOneRowAndCommonE001()
    {
        using var host = WithProbe();
        var client = await UserClientAsync(host);

        var (itemRows, _) = await CallAndCollectAsync(client, McpLogProbeTools.ItemTool, new { secret = McpLogProbeTools.Secret });
        var (throwRows, _) = await CallAndCollectAsync(client, McpLogProbeTools.ThrowTool, new { secret = McpLogProbeTools.Secret });

        itemRows.Should().ContainSingle().Which.Log.Should().Match<McpCallLog>(l => l.RowCount == 1 && l.ResultCode == null);
        throwRows.Should().ContainSingle().Which.Log.Should().Match<McpCallLog>(
            l => l.RowCount == 0 && l.ResultCode == McpOptions.ServerErrorCode);
    }

    [Fact, Trait("Id", "BC-UT-697"), Trait("Rule", "BC-BR-697")]
    public async Task ArgumentValuesAndResponseData_AreNeitherLoggedNorStored()
    {
        using var host = WithProbe();
        var client = await UserClientAsync(host);
        var messagesBefore = factory.LogMessages.Count;

        var (rows, events) = await CallAndCollectAsync(client, McpLogProbeTools.ListTool, new { secret = McpLogProbeTools.Secret });

        var stored = JsonSerializer.Serialize(rows.Select(r => r.Log));
        stored.Should().NotContain(McpLogProbeTools.Secret).And.NotContain(McpLogProbeTools.ResponseValue);
        foreach (var e in events)
        {
            e.Properties.Select(p => p.Key).Should().NotContain(["secret", "arguments", "items"]);
            e.Properties.Select(p => Convert.ToString(p.Value, System.Globalization.CultureInfo.InvariantCulture))
                .Should().NotContain(v => v != null && (v.Contains(McpLogProbeTools.Secret) || v.Contains(McpLogProbeTools.ResponseValue)));
        }
        factory.LogMessages.Skip(messagesBefore)
            .Should().NotContain(m => m.Contains(McpLogProbeTools.Secret) || m.Contains(McpLogProbeTools.ResponseValue));
    }

    [Fact, Trait("Id", "BC-UT-697"), Trait("Rule", "BC-BR-697")]
    public async Task EachCaller_RowsOnlyInItsOwnCompany()
    {
        using var host = WithProbe();
        var user = await UserClientAsync(host);
        var key = KeyClient(host);

        var (userRows, _) = await CallAndCollectAsync(user, McpLogProbeTools.ListTool, new { secret = "a" });
        var (keyRows, _) = await CallAndCollectAsync(key, McpLogProbeTools.ListTool, new { secret = "b" });

        userRows.Should().ContainSingle().Which.CompanyId.Should().Be(ApiFactory.CompanyId);
        keyRows.Should().ContainSingle().Which.CompanyId.Should().Be(ApiFactory.ApiKeyCompanyId);
        userRows.Concat(keyRows).Where(r => r.CompanyId != ApiFactory.CompanyId && r.CompanyId != ApiFactory.ApiKeyCompanyId)
            .Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-697"), Trait("Rule", "BC-BR-697")]
    public async Task RowNotSaved_ToolResultStillReturned_WithAWarning()
    {
        using var host = WithProbe();
        var client = await UserClientAsync(host);
        var eventsBefore = factory.LogEvents.Count;
        factory.McpCallLogs.Fail = true;
        try
        {
            var response = await CallAsync(client, "tools/call", new { name = McpLogProbeTools.ListTool, arguments = new { secret = "x" } });

            var result = response.GetProperty("result");
            (result.TryGetProperty("isError", out var isError) && isError.GetBoolean()).Should().BeFalse();
            result.GetProperty("structuredContent").GetProperty("items").GetArrayLength().Should().Be(3);
        }
        finally
        {
            factory.McpCallLogs.Fail = false;
        }

        var events = factory.LogEvents.Skip(eventsBefore).ToList();
        events.Should().Contain(e => e.EventId.Name == McpCallLogWriter.EventName, "the log event is written before the row");
        events.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains(McpLogProbeTools.ListTool));
    }

    [Fact, Trait("Id", "BC-UT-697"), Trait("Rule", "BC-BR-697")]
    public void Measure_ReadsOnlyTheShapeOfTheResult()
    {
        var list = McpToolResults.Ok(new McpListResult<string>(["a", "b"], Truncated: false));
        var none = McpToolResults.Ok(new McpItemResult<string>(null));
        var error = McpToolResults.Error(new McpToolError("BC-E-999", "no"));
        var longName = new string('t', 80);

        McpCallLogFilter.Measure("x", list, TimeSpan.FromMilliseconds(12.4)).Should().Be(new McpToolCall("x", 2, false, 12, null));
        McpCallLogFilter.Measure("x", none, TimeSpan.Zero).Should().Be(new McpToolCall("x", 0, false, 0, null));
        McpCallLogFilter.Measure("x", error, TimeSpan.Zero).Should().Be(new McpToolCall("x", 0, false, 0, "BC-E-999"));
        McpCallLogFilter.Measure("x", new CallToolResult { IsError = true }, TimeSpan.Zero).ResultCode.Should().Be(McpOptions.ServerErrorCode);
        McpCallLogFilter.Measure(longName, null, TimeSpan.Zero).Should().Be(
            new McpToolCall(longName[..McpCallLogFilter.ToolNameMaxLength], 0, false, 0, McpOptions.ServerErrorCode));
    }

    /// <summary>Calls one tool and returns the sys_mcp_call_log rows and McpToolCall events it added.</summary>
    private async Task<(List<(McpCallLog Log, long CompanyId)> Rows, List<CapturedLogEvent> Events)> CallAndCollectAsync(
        HttpClient client, string tool, object arguments)
    {
        var rowsBefore = factory.McpCallLogs.Rows.Count;
        var eventsBefore = factory.LogEvents.Count;

        await CallAsync(client, "tools/call", new { name = tool, arguments });

        return (factory.McpCallLogs.Rows.Skip(rowsBefore).ToList(),
            factory.LogEvents.Skip(eventsBefore).Where(e => e.EventId.Name == McpCallLogWriter.EventName).ToList());
    }

    private WebApplicationFactory<Program> WithProbe() =>
        factory.WithWebHostBuilder(b => b.ConfigureTestServices(services => services.AddMcpServer().WithTools<McpLogProbeTools>()));

    private static HttpClient KeyClient(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(AuthRoutes.ApiKeyHeader, ApiFactory.ApiKey);
        return client;
    }

    private static async Task<HttpClient> UserClientAsync(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        using var login = await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, ApiFactory.UserId, ApiFactory.Password));
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken);
        return client;
    }

    private static async Task<JsonElement> CallAsync(HttpClient client, string method, object parameters)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, McpOptions.Path)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params = parameters }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", ProtocolVersion);
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        var json = response.Content.Headers.ContentType?.MediaType == "text/event-stream"
            ? body.Split('\n').Select(l => l.TrimEnd('\r')).Last(l => l.StartsWith("data:", StringComparison.Ordinal))["data:".Length..]
            : body;
        return JsonDocument.Parse(json).RootElement.Clone();
    }
}

/// <summary>Test-only tools with an argument whose value must never reach a log: a list, one item, a tool error and a throw.</summary>
[McpServerToolType]
public sealed class McpLogProbeTools
{
    public const string ListTool = "probe_log_list";
    public const string ItemTool = "probe_log_item";
    public const string ErrorTool = "probe_log_error";
    public const string ThrowTool = "probe_log_throw";
    public const string Secret = "S3CRET-ARGUMENT-VALUE";
    public const string ResponseValue = "PRIVATE-RESPONSE-VALUE";

    [McpServerTool(Name = ListTool), Description("List probe.")]
    public static CallToolResult List(string secret) =>
        McpToolResults.Ok(new McpListResult<string>([ResponseValue, ResponseValue + secret.Length, "c"], Truncated: true));

    [McpServerTool(Name = ItemTool), Description("Item probe.")]
    public static CallToolResult Item(string secret) => McpToolResults.Ok(new McpItemResult<string>(ResponseValue + secret.Length));

    [McpServerTool(Name = ErrorTool), Description("Error probe.")]
    public static CallToolResult Error(string secret) =>
        McpToolResults.Error(new McpToolError(ProblemCodes.Forbidden, "No permission " + secret.Length));

    [McpServerTool(Name = ThrowTool), Description("Throw probe.")]
    public static CallToolResult Throw(string secret) => throw new InvalidOperationException("boom " + secret.Length);
}
