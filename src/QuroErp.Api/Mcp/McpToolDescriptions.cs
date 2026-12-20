using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Localization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace QuroErp.Api.Mcp;

/// <summary>
/// Tool and argument descriptions in the request language (mcp-server.md 3장, i18n.md): tools/list replaces each description
/// with the ApiResource text <c>Mcp.Tool.{tool}</c> and <c>Mcp.Tool.{tool}.{argument}</c> when there is one. The registered
/// tools are copied, never changed, so one language never leaks into another request.
/// </summary>
public static class McpToolDescriptions
{
    public const string KeyPrefix = "Mcp.Tool.";

    public static string ToolKey(string tool) => KeyPrefix + tool;

    public static string ArgumentKey(string tool, string argument) => $"{KeyPrefix}{tool}.{argument}";

    /// <summary>The tools/list filter.</summary>
    public static McpRequestHandler<ListToolsRequestParams, ListToolsResult> Filter(
        McpRequestHandler<ListToolsRequestParams, ListToolsResult> next) => async (context, cancellationToken) =>
    {
        var result = await next(context, cancellationToken);
        var localizer = context.Services?.GetService<IStringLocalizer<ApiResource>>();
        if (localizer is null)
        {
            return result;
        }
        return new ListToolsResult
        {
            Tools = [.. result.Tools.Select(t => Localize(t, localizer))],
            NextCursor = result.NextCursor,
            Meta = result.Meta,
        };
    };

    /// <summary>A copy of <paramref name="tool"/> with the descriptions the resources have for it.</summary>
    public static Tool Localize(Tool tool, IStringLocalizer localizer)
    {
        var copy = JsonSerializer.Deserialize<Tool>(JsonSerializer.SerializeToUtf8Bytes(tool, McpJsonUtilities.DefaultOptions), McpJsonUtilities.DefaultOptions)!;
        if (Text(localizer, ToolKey(tool.Name)) is { } description)
        {
            copy.Description = description;
        }
        if (JsonNode.Parse(copy.InputSchema.GetRawText()) is JsonObject schema && schema["properties"] is JsonObject properties)
        {
            var changed = false;
            foreach (var (name, property) in properties)
            {
                if (property is JsonObject argument && Text(localizer, ArgumentKey(tool.Name, name)) is { } text)
                {
                    argument["description"] = text;
                    changed = true;
                }
            }
            if (changed)
            {
                copy.InputSchema = JsonSerializer.SerializeToElement(schema, McpJsonUtilities.DefaultOptions);
            }
        }
        return copy;
    }

    private static string? Text(IStringLocalizer localizer, string key) =>
        localizer[key] is { ResourceNotFound: false, Value: { Length: > 0 } value } ? value : null;
}
