using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Contracts.Mm.OnHand;
using QuroErp.Contracts.Mm.Warehouses;

namespace QuroErp.Api.Mcp.Tools;

/// <summary>
/// Stock tool <c>stock_on_hand</c> (TASK-CORE-143, mcp-server.md 3장): item and warehouse codes → ids through the REST lists,
/// then <c>GET /api/mm/onhand</c>. Permission and company isolation stay with the REST API (BC-BR-693): without the inventory
/// statement screen the tool answers the error Common-E-007; an unknown code (also another company's) is an empty result.
/// </summary>
[McpServerToolType]
public sealed class StockTools
{
    public const string StockOnHandTool = "stock_on_hand";

    /// <summary>Page size of the item code lookup: the largest page of the item list API.</summary>
    private const int LookupPageSize = ItemRoutes.MaxPageSize;

    [McpServerTool(Name = StockOnHandTool, ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Current on-hand quantity of an item by warehouse. Lot-managed items are listed by Location and Lot with the expiry date.")]
    public static async Task<CallToolResult> StockOnHand(
        IQuroRestClient rest,
        McpRowLimit rowLimit,
        [Description("Item code (exact).")] string itemCode,
        [Description("Warehouse code (exact). Empty: every warehouse.")] string? warehouseCode = null,
        [Description("Most rows to return. Default 50, at most 200.")] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(itemCode))
        {
            return Empty(rowLimit, limit);
        }

        var item = await FindItemIdAsync(rest, itemCode.Trim(), cancellationToken);
        if (item.Error is { } itemError)
        {
            return McpToolResults.Error(itemError);
        }
        if (item.Id is not { } itemId)
        {
            return Empty(rowLimit, limit);
        }

        long? warehouseId = null;
        if (!string.IsNullOrWhiteSpace(warehouseCode))
        {
            var warehouse = await FindWarehouseIdAsync(rest, warehouseCode.Trim(), cancellationToken);
            if (warehouse.Error is { } warehouseError)
            {
                return McpToolResults.Error(warehouseError);
            }
            if (warehouse.Id is null)
            {
                return Empty(rowLimit, limit);
            }
            warehouseId = warehouse.Id;
        }

        var size = rowLimit.Resolve(limit);
        var query = string.Create(CultureInfo.InvariantCulture, $"/{OnHandRoutes.Base}?itemId={itemId}&page=1&size={size}");
        if (warehouseId is { } id)
        {
            query += string.Create(CultureInfo.InvariantCulture, $"&warehouseId={id}");
        }
        var onHand = await rest.GetAsync<OnHandListDto>(query, cancellationToken);
        if (onHand.Error is { } error)
        {
            return McpToolResults.Error(error);
        }
        if (onHand.IsNotFound || onHand.Value is not { } list)
        {
            return Empty(rowLimit, limit);
        }
        return McpToolResults.Ok(rowLimit.Take(list.Items.Select(StockOnHandRow.From), limit, list.Total));
    }

    /// <summary>The id of the item whose code is <paramref name="itemCode"/>, reading the code prefix pages of the item list.</summary>
    private static async Task<(long? Id, McpToolError? Error)> FindItemIdAsync(
        IQuroRestClient rest, string itemCode, CancellationToken cancellationToken)
    {
        for (var page = 1; ; page++)
        {
            var path = string.Create(CultureInfo.InvariantCulture,
                $"/{ItemRoutes.Base}?itemCd={Uri.EscapeDataString(itemCode)}&page={page}&size={LookupPageSize}");
            var result = await rest.GetAsync<ItemListDto>(path, cancellationToken);
            if (result.Error is { } error)
            {
                return (null, error);
            }
            if (result.Value is not { } list)
            {
                return (null, null);
            }
            if (MatchCode(list.Items, i => i.ItemCd, itemCode) is { } match)
            {
                return (match.Id, null);
            }
            if (list.Items.Count < LookupPageSize || page * LookupPageSize >= list.Total)
            {
                return (null, null);
            }
        }
    }

    /// <summary>The id of the warehouse whose code is <paramref name="warehouseCode"/>, also when not in use (stock may remain).</summary>
    private static async Task<(long? Id, McpToolError? Error)> FindWarehouseIdAsync(
        IQuroRestClient rest, string warehouseCode, CancellationToken cancellationToken)
    {
        var result = await rest.GetAsync<List<WarehouseDto>>($"/{WarehouseRoutes.Base}?includeInactive=true", cancellationToken);
        if (result.Error is { } error)
        {
            return (null, error);
        }
        return (result.Value is { } list ? MatchCode(list, w => w.WarehouseCode, warehouseCode)?.Id : null, null);
    }

    /// <summary>The row with exactly this code, else the only row with this code in another case.</summary>
    private static T? MatchCode<T>(IReadOnlyList<T> rows, Func<T, string> code, string wanted) where T : class
    {
        if (rows.FirstOrDefault(r => string.Equals(code(r), wanted, StringComparison.Ordinal)) is { } exact)
        {
            return exact;
        }
        var ignoringCase = rows.Where(r => string.Equals(code(r), wanted, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return ignoringCase.Count == 1 ? ignoringCase[0] : null;
    }

    private static CallToolResult Empty(McpRowLimit rowLimit, int? limit) =>
        McpToolResults.Ok(rowLimit.Take(Array.Empty<StockOnHandRow>(), limit, 0));
}

/// <summary>
/// One row of <c>stock_on_hand</c>: the on hand of an item in a warehouse on a Location and Lot. Location '*' and Lot '*' are
/// the system keys of items without Locations or Lots; ExpiryDate is the Lot's expiry date, null when it has none.
/// </summary>
public sealed record StockOnHandRow(
    string ItemCode,
    string? ItemName,
    string? Unit,
    string WarehouseCode,
    string WarehouseName,
    string LocationCode,
    string LotNo,
    DateOnly? ExpiryDate,
    decimal OnHandQty)
{
    public static StockOnHandRow From(OnHandRowDto row) => new(
        row.ItemCd, row.ItemName, row.Unit, row.WarehouseCode, row.WarehouseName, row.LocationCode, row.LotNo, row.ExpiryDt,
        row.OnHandQty);
}
