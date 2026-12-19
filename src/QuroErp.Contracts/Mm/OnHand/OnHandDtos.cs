namespace QuroErp.Contracts.Mm.OnHand;

/// <summary>On-hand search routes (TASK-CORE-142, mcp-server.md "stock_on_hand").</summary>
public static class OnHandRoutes
{
    public const string Base = "api/mm/onhand";

    /// <summary>Default and largest page size (api.md "기타").</summary>
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 500;
}

/// <summary>GET {Base}?itemId=&amp;warehouseId=&amp;page=&amp;size=. Every condition is optional; pages start at 1.</summary>
public sealed class OnHandQuery
{
    public long? ItemId { get; init; }

    public long? WarehouseId { get; init; }

    /// <summary>1-based.</summary>
    public int Page { get; init; } = 1;

    public int Size { get; init; } = OnHandRoutes.DefaultPageSize;
}

/// <summary>
/// One mm_onhand key (item, warehouse, Location, Lot) of the signed-in company whose on hand is not zero (inventory.md,
/// mcp-server.md 3장). Location '*' and Lot '*' are the system keys; ExpiryDt is the Lot's expiry date, null when it has none.
/// </summary>
public sealed record OnHandRowDto(
    long ItemId,
    string ItemCd,
    string? ItemName,
    string? Unit,
    long WarehouseId,
    string WarehouseCode,
    string WarehouseName,
    long LocationId,
    string LocationCode,
    long LotId,
    string LotNo,
    DateOnly? ExpiryDt,
    decimal OnHandQty);

/// <summary>A page of on-hand rows in item code, warehouse code, Location code and Lot number order, and the row count of the conditions.</summary>
public sealed record OnHandListDto(IReadOnlyList<OnHandRowDto> Items, int Total);
