using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using QuroErp.Contracts.Bc.Items;

namespace QuroErp.Api.Mcp;

/// <summary>An item in <c>item_search</c>: code, name, unit, item type and valid flag only. Never prices or costs (BC-BR-693).</summary>
public sealed record McpItemSummary(string ItemCode, string? ItemName, string? Unit, string? ItemType, string? ValidFlag);

/// <summary>An item in <c>item_get</c>: the summary fields plus item class, lot management and barcode. Never prices or costs (BC-BR-693).</summary>
public sealed record McpItemDetail(
    string ItemCode, string? ItemName, string? Unit, string? ItemType, string? ValidFlag, string? ItemClass, bool LotManaged, string? Barcode);

/// <summary>
/// Item tools (mcp-server.md 3장): thin adapters over <c>GET /api/bc/items</c>. Permissions and company isolation stay with
/// the REST API (BC-BR-692, BC-BR-693). Descriptions here are the English fallback; tools/list shows the resource text
/// of the request language (<see cref="McpToolDescriptions"/>).
/// </summary>
[McpServerToolType]
public static class ItemTools
{
    public const string SearchTool = "item_search";
    public const string GetTool = "item_get";

    [McpServerTool(Name = SearchTool, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Searches items by part of the item code or name. Returns item code, name, unit, item type and valid flag.")]
    public static async Task<CallToolResult> SearchAsync(
        IQuroRestClient rest,
        McpRowLimit rowLimit,
        [Description("Part of the item code or item name. Empty: all items.")] string? query = null,
        [Description("Item type code, e.g. INVENTORY, KIT, SET, SERVICE. Empty: all types.")] string? itemType = null,
        [Description("Most rows to return. Default 50, at most 200.")] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var take = rowLimit.Resolve(limit);
        var path = $"/{ItemRoutes.Base}?page=1&size={take.ToString(CultureInfo.InvariantCulture)}"
            + Parameter("query", query) + Parameter("itemType", itemType?.Trim().ToUpperInvariant());
        var result = await rest.GetAsync<ItemListDto>(path, cancellationToken);
        if (result.Error is { } error)
        {
            return McpToolResults.Error(error);
        }
        var items = result.Value?.Items ?? [];
        return McpToolResults.Ok(rowLimit.Take(items.Select(ToSummary), limit, result.Value?.Total ?? items.Count));
    }

    [McpServerTool(Name = GetTool, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Reads one item by item code: code, name, unit, item type, valid flag, item class, lot management and barcode. "
        + "item is null when there is no such item.")]
    public static async Task<CallToolResult> GetAsync(
        IQuroRestClient rest,
        [Description("Item code (exact).")] string itemCode,
        CancellationToken cancellationToken = default)
    {
        var code = itemCode?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code))
        {
            return McpToolResults.Ok(new McpItemResult<McpItemDetail>(null));
        }

        // Code → id through the list API (prefix match), then the one-record API (mcp-server.md 3장)
        long? id = null;
        for (var page = 1; id is null; page++)
        {
            var list = await rest.GetAsync<ItemListDto>(
                $"/{ItemRoutes.Base}?itemCd={Uri.EscapeDataString(code)}&page={page.ToString(CultureInfo.InvariantCulture)}"
                + $"&size={ItemRoutes.MaxPageSize.ToString(CultureInfo.InvariantCulture)}",
                cancellationToken);
            if (list.Error is { } error)
            {
                return McpToolResults.Error(error);
            }
            var rows = list.Value?.Items ?? [];
            id = rows.FirstOrDefault(i => string.Equals(i.ItemCd, code, StringComparison.OrdinalIgnoreCase))?.Id;
            if (rows.Count < ItemRoutes.MaxPageSize || page * ItemRoutes.MaxPageSize >= (list.Value?.Total ?? 0))
            {
                break;
            }
        }
        if (id is null)
        {
            return McpToolResults.Ok(new McpItemResult<McpItemDetail>(null));
        }

        var item = await rest.GetAsync<ItemDto>($"/{ItemRoutes.Base}/{id.Value.ToString(CultureInfo.InvariantCulture)}", cancellationToken);
        if (item.Error is { } itemError)
        {
            return McpToolResults.Error(itemError);
        }
        // 404 (gone, or another company's id): "not found", never an error (BC-BR-693)
        return McpToolResults.Ok(new McpItemResult<McpItemDetail>(item.Value is { } dto ? ToDetail(dto) : null));
    }

    private static McpItemSummary ToSummary(ItemDto i) => new(i.ItemCd, i.ItemName, i.Unit, i.ItemType, i.ValidFlag);

    private static McpItemDetail ToDetail(ItemDto i) =>
        new(i.ItemCd, i.ItemName, i.Unit, i.ItemType, i.ValidFlag, i.ItemClass, i.LotManaged, i.UpcCode);

    private static string Parameter(string name, string? value) =>
        string.IsNullOrWhiteSpace(value) ? "" : $"&{name}={Uri.EscapeDataString(value.Trim())}";
}
