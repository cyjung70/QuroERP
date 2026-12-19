using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace QuroErp.Api.Mcp;

/// <summary>Builds tool results: structured JSON plus the same JSON as text for clients without structured content (mcp-server.md 3장).</summary>
public static class McpToolResults
{
    /// <summary>A successful result, e.g. <see cref="McpListResult{T}"/> or <see cref="McpItemResult{T}"/>.</summary>
    public static CallToolResult Ok<T>(T value) => Build(JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web), isError: false);

    /// <summary>A tool error (<c>isError: true</c>) with code, message and errors[], never any data (BC-BR-693).</summary>
    public static CallToolResult Error(McpToolError error) =>
        Build(JsonSerializer.SerializeToElement(error, JsonSerializerOptions.Web), isError: true);

    private static CallToolResult Build(JsonElement json, bool isError) => new()
    {
        IsError = isError,
        StructuredContent = json,
        Content = [new TextContentBlock { Text = json.GetRawText() }],
    };
}
