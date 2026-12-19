using System.Text.Json;

namespace QuroErp.Api.Mcp;

/// <summary>
/// The only way an MCP tool reads data: a REST <c>GET</c> on the same Api with the caller's own authentication
/// (mcp-server.md 2장, BC-BR-691, BC-BR-692). Permissions and company isolation stay with the REST API (BC-BR-693).
/// </summary>
public interface IQuroRestClient
{
    /// <summary>
    /// Calls <c>GET <paramref name="pathAndQuery"/></c> (relative, e.g. <c>/api/bc/items?query=A</c>) and maps the answer:
    /// 2xx → value, 404 → not found, other failures → a tool error (<see cref="RestResult{T}"/>).
    /// </summary>
    Task<RestResult<T>> GetAsync<T>(string pathAndQuery, CancellationToken cancellationToken);
}

/// <summary>A tool error: code, message in the request language, and the REST <c>errors[]</c> when there were any.</summary>
public sealed record McpToolError(string Code, string Message, JsonElement? Errors = null);

/// <summary>Answer of a REST call: a value, "not found" (404, also another company's id), or a tool error.</summary>
public sealed record RestResult<T>
{
    public T? Value { get; init; }

    /// <summary>404: the tool returns a "not found" result, never an error, so another company's data is not revealed.</summary>
    public bool IsNotFound { get; init; }

    public McpToolError? Error { get; init; }

    public bool IsSuccess => Error is null && !IsNotFound;
}
