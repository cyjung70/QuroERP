using QuroErp.Domain.Common.Auth;

namespace QuroErp.Domain.Common.Mcp;

/// <summary>
/// One MCP tool call (sys_mcp_call_log, BC-BR-697). Never holds tool argument values or response data.
/// </summary>
/// <param name="AppUserId">sys_app_user.id of a JWT caller, null for an API key caller.</param>
/// <param name="ApiClientId">sys_api_client.id of an API key caller, null for a JWT caller.</param>
/// <param name="ToolName">The called tool, at most 64 characters (sys_mcp_call_log.tool_name).</param>
/// <param name="Edition">One of <see cref="Editions"/>, decided by the server.</param>
/// <param name="LicenseState">One of <see cref="LicenseStates"/>, decided by the server.</param>
/// <param name="RowCount">Rows in the tool result: the items, 1 or 0 for a single-item result, 0 for a tool error.</param>
/// <param name="Truncated">The result was cut at the row limit (BC-BR-695).</param>
/// <param name="DurationMs">Time the tool took, in milliseconds.</param>
/// <param name="ResultCode">Null for a success, the tool error code otherwise.</param>
public sealed record McpCallLog(
    long? AppUserId,
    long? ApiClientId,
    string ToolName,
    string Edition,
    string LicenseState,
    int RowCount,
    bool Truncated,
    int DurationMs,
    string? ResultCode)
{
    /// <summary>Always AI: every MCP call is an AI client call (BC-BR-694).</summary>
    public string ClientType { get; } = ClientTypes.Ai;
}
