using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace QuroErp.Api.Mcp;

/// <summary>
/// What one tool call leaves in the logs (BC-BR-697): the tool, the row count, <c>truncated</c>, the time and the result code.
/// Never any argument value or response data.
/// </summary>
/// <param name="ToolName">The called tool, cut to <see cref="McpCallLogFilter.ToolNameMaxLength"/> characters.</param>
/// <param name="RowCount">Items in a list result, 1 or 0 for a single-item result, 0 for a tool error.</param>
/// <param name="Truncated">The result was cut at the row limit.</param>
/// <param name="DurationMs">Time the tool took, in milliseconds.</param>
/// <param name="ResultCode">Null for a success, the tool error code otherwise.</param>
public sealed record McpToolCall(string ToolName, int RowCount, bool Truncated, int DurationMs, string? ResultCode);

/// <summary>Writes the structured log event and the sys_mcp_call_log row of a tool call. Never throws to the caller.</summary>
public interface IMcpCallLogWriter
{
    Task WriteAsync(McpToolCall toolCall, CancellationToken cancellationToken);
}

/// <summary>
/// The tools/call filter (mcp-server.md 5장): one place that logs every tool call, so no tool has logging code of its own.
/// The tool result goes back unchanged even when the log cannot be written.
/// </summary>
public static partial class McpCallLogFilter
{
    /// <summary>Length of sys_mcp_call_log.tool_name.</summary>
    public const int ToolNameMaxLength = 64;

    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Filter(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) => async (context, cancellationToken) =>
    {
        var started = Stopwatch.GetTimestamp();
        CallToolResult? result = null;
        try
        {
            result = await next(context, cancellationToken);
            return result;
        }
        finally
        {
            var call = Measure(context.Params?.Name, result, Stopwatch.GetElapsedTime(started));
            await WriteAsync(context.Services, call);
        }
    };

    /// <summary>The log values of a call. A call that threw (no result) counts as Common-E-001.</summary>
    public static McpToolCall Measure(string? toolName, CallToolResult? result, TimeSpan elapsed)
    {
        var name = toolName ?? "";
        if (name.Length > ToolNameMaxLength)
        {
            name = name[..ToolNameMaxLength];
        }
        var durationMs = (int)Math.Min(int.MaxValue, Math.Max(0, Math.Round(elapsed.TotalMilliseconds)));
        if (result is null)
        {
            return new McpToolCall(name, 0, false, durationMs, McpOptions.ServerErrorCode);
        }

        var json = result.StructuredContent is { ValueKind: JsonValueKind.Object } content ? content : (JsonElement?)null;
        if (result.IsError == true)
        {
            var code = json is { } error && error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String
                && c.GetString() is { Length: > 0 } text
                    ? text
                    : McpOptions.ServerErrorCode;
            return new McpToolCall(name, 0, false, durationMs, code);
        }

        var rows = 0;
        var truncated = false;
        if (json is { } body)
        {
            if (body.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                rows = items.GetArrayLength();
            }
            else if (body.TryGetProperty("item", out var item))
            {
                rows = item.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? 0 : 1;
            }
            truncated = body.TryGetProperty("truncated", out var flag) && flag.ValueKind == JsonValueKind.True;
        }
        return new McpToolCall(name, rows, truncated, durationMs, null);
    }

    private static async Task WriteAsync(IServiceProvider? services, McpToolCall call)
    {
        if (services?.GetService<IMcpCallLogWriter>() is not { } writer)
        {
            return;
        }
        try
        {
            // Not the request's token: a caller that hangs up still leaves its row
            await writer.WriteAsync(call, CancellationToken.None);
        }
#pragma warning disable CA1031 // A log that cannot be written must never change the tool result (mcp-server.md 5장)
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (services.GetService<ILoggerFactory>() is { } factory)
            {
                LogWriteFailed(factory.CreateLogger(typeof(McpCallLogFilter)), ex, call.ToolName);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The MCP tool call log of {ToolName} was not written.")]
    private static partial void LogWriteFailed(ILogger logger, Exception exception, string toolName);
}
