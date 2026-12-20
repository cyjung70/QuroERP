using System.Globalization;
using QuroErp.Api.Common.Auth;
using QuroErp.Api.Mcp;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Mcp;
using QuroErp.Domain.Common.Mcp;

namespace QuroErp.Api.Common.McpLogs;

/// <summary>
/// Writes each MCP tool call to the request log (event <see cref="EventName"/>) and to sys_mcp_call_log (mcp-server.md 5장,
/// BC-BR-697). The caller is the user of a JWT (<c>app_user_id</c>) or the API key (<c>api_client_id</c>); the company is the
/// one of the token or key. Lives outside <c>QuroErp.Api.Mcp</c> because the tools never reach the Application layer (BC-BR-692).
/// A row that cannot be saved leaves a warning only.
/// </summary>
public sealed partial class McpCallLogWriter(
    IHttpContextAccessor httpContextAccessor,
    IEditionInfo edition,
    ILicenseStateProvider license,
    McpCallLogService service,
    ILogger<McpCallLogWriter> logger) : IMcpCallLogWriter
{
    public const string EventName = "McpToolCall";
    public static readonly EventId Event = new(697, EventName);

    public const string AppUserIdProperty = "app_user_id";
    public const string ApiClientIdProperty = "api_client_id";
    public const string CompanyIdProperty = "company_id";
    public const string ToolNameProperty = "tool_name";
    public const string RowCountProperty = "row_count";
    public const string TruncatedProperty = "truncated";
    public const string DurationMsProperty = "duration_ms";
    public const string ResultCodeProperty = "result_code";

    public async Task WriteAsync(McpToolCall toolCall, CancellationToken cancellationToken)
    {
        var user = httpContextAccessor.HttpContext?.User;
        var companyId = user?.GetCompanyId();
        var apiClientId = user?.GetApiClientId();
        var appUserId = apiClientId is null && long.TryParse(
            user?.FindFirst(AuthClaims.Subject)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
                ? id
                : (long?)null;
        var log = new McpCallLog(appUserId, apiClientId, toolCall.ToolName, edition.Edition, license.LicenseState,
            toolCall.RowCount, toolCall.Truncated, toolCall.DurationMs, toolCall.ResultCode);

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.Log(LogLevel.Information, Event, Properties(log, companyId), null, static (state, _) => Message(state));
        }

        if (companyId is not { } company)
        {
            // /mcp requires a signed-in caller, so this does not happen; without a company no row may be written
            LogNoCompany(logger, toolCall.ToolName);
            return;
        }
        try
        {
            await service.RecordAsync(log, company, cancellationToken);
        }
#pragma warning disable CA1031 // A row that cannot be saved must never change the tool result (mcp-server.md 5장)
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogSaveFailed(logger, ex, toolCall.ToolName);
        }
    }

    /// <summary>The properties of the McpToolCall event: the usage codes, the caller, the company and the call values only.</summary>
    public static IReadOnlyList<KeyValuePair<string, object?>> Properties(McpCallLog log, long? companyId) =>
    [
        new(UsageLogScopeMiddleware.ClientTypeProperty, log.ClientType),
        new(UsageLogScopeMiddleware.EditionProperty, log.Edition),
        new(UsageLogScopeMiddleware.LicenseStateProperty, log.LicenseState),
        new(AppUserIdProperty, log.AppUserId),
        new(ApiClientIdProperty, log.ApiClientId),
        new(CompanyIdProperty, companyId),
        new(ToolNameProperty, log.ToolName),
        new(RowCountProperty, log.RowCount),
        new(TruncatedProperty, log.Truncated),
        new(DurationMsProperty, log.DurationMs),
        new(ResultCodeProperty, log.ResultCode),
        new("{OriginalFormat}", "MCP tool call {tool_name}: {row_count} rows, truncated {truncated}, {duration_ms} ms, result {result_code}"),
    ];

    private static string Message(IReadOnlyList<KeyValuePair<string, object?>> state)
    {
        object? Value(string name) => state.FirstOrDefault(p => p.Key == name).Value;
        return string.Create(CultureInfo.InvariantCulture,
            $"MCP tool call {Value(ToolNameProperty)}: {Value(RowCountProperty)} rows, truncated {Value(TruncatedProperty)}, "
            + $"{Value(DurationMsProperty)} ms, result {Value(ResultCodeProperty) ?? "OK"}");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The MCP tool call of {ToolName} has no company; no sys_mcp_call_log row was written.")]
    private static partial void LogNoCompany(ILogger logger, string toolName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The sys_mcp_call_log row of {ToolName} was not saved.")]
    private static partial void LogSaveFailed(ILogger logger, Exception exception, string toolName);
}
