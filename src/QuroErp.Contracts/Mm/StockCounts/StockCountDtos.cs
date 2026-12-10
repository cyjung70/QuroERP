namespace QuroErp.Contracts.Mm.StockCounts;

/// <summary>Stock count API routes (MM-UC-006).</summary>
public static class StockCountRoutes
{
    /// <summary>GET ?from=&amp;to=&amp;ctNo=&amp;warehouseId= : counts, newest first, for any signed-in user. POST: a new count.</summary>
    public const string Base = "api/mm/stock-counts";

    /// <summary>GET one count with its lines, PUT a change of its remarks (updatedAt required), DELETE ?updatedAt=.</summary>
    public const string ById = Base + "/{id:long}";

    /// <summary>
    /// GET ?warehouseId=&amp;ctDt=&amp;itemClass=&amp;itemId=&amp;validFlag= : the count sheet, the book qty of every countable item
    /// in the warehouse at the count date per Location and Lot (MM-BR-301, MM-BR-358), for any signed-in user.
    /// </summary>
    public const string Sheet = Base + "/sheet";

    /// <summary>The most rows a list returns.</summary>
    public const int MaxListSize = 1000;

    /// <summary>The validFlag value that lists items in use and not in use alike (code DISPLAY_OPTIONS).</summary>
    public const string AllValidFlags = "ALL";
}

/// <summary>Count list conditions; every condition is optional.</summary>
public sealed class StockCountSearchQuery
{
    /// <summary>Count date from, inclusive.</summary>
    public DateOnly? From { get; init; }

    /// <summary>Count date to, inclusive.</summary>
    public DateOnly? To { get; init; }

    /// <summary>Start of the count number.</summary>
    public string? CtNo { get; init; }

    public long? WarehouseId { get; init; }
}

/// <summary>
/// Count sheet conditions (MM-BR-301). WarehouseId is required: the screen starts it at the signed-in user's default warehouse
/// (MM-BR-703). CtDt null is today. ItemClass (code ITEM_CLASS) and ItemId narrow the items. ValidFlag (code DISPLAY_OPTIONS) null is Y; ALL
/// lists items in use and not in use.
/// </summary>
public sealed class StockCountSheetQuery
{
    public long? WarehouseId { get; init; }

    public DateOnly? CtDt { get; init; }

    public string? ItemClass { get; init; }

    public long? ItemId { get; init; }

    public string? ValidFlag { get; init; }
}

/// <summary>
/// One count sheet row: the book qty and amount of the item's Location and Lot in the warehouse at the end of the count date
/// (MM-BR-302). An item without a balance there has one row at Location and Lot '*' with qty 0. NewQty starts as OldQty (MM-BR-301).
/// </summary>
public sealed record StockCountSheetLineDto(
    long ItemId, string ItemCd, string? ItemName, string? Unit, long LocationId, string LocationCode, long LotId, string LotNo,
    decimal OldQty, decimal OldAmt);

/// <summary>The count sheet: the warehouse and date it was read for, and its rows by item code, Location and Lot.</summary>
public sealed record StockCountSheetDto(long WarehouseId, string WarehouseCode, DateOnly CtDt, IReadOnlyList<StockCountSheetLineDto> Lines);

/// <summary>One count. DifAmt is the sum of its lines' difference amounts.</summary>
public sealed record StockCountSummaryDto(
    long Id, string CtNo, DateOnly CtDt, long WarehouseId, string WarehouseCode, int LineCount, decimal DifAmt, string? Remarks,
    DateTimeOffset UpdatedAt);

/// <summary>
/// One line: the book qty and amount at the count date (Old), the count (New) and the difference (Dif) of the item's Location and
/// Lot. Prc is the moving average cost the difference amount took (MM-BR-302, MM-BR-303).
/// </summary>
public sealed record StockCountLineDto(
    long Id, int Seq, long ItemId, string ItemCd, string? ItemName, string? Unit, long LocationId, string LocationCode, long LotId,
    string LotNo, decimal OldQty, decimal OldAmt, decimal NewQty, decimal NewAmt, decimal DifQty, decimal DifAmt, decimal Prc);

/// <summary>A count with its lines in seq order.</summary>
public sealed record StockCountDto(StockCountSummaryDto Header, IReadOnlyList<StockCountLineDto> Lines);

/// <summary>
/// A new count, or a change of a saved one. CtDt null is today. WarehouseId is required on a new count: one warehouse for the
/// whole count (MM-BR-703). A change may only change Remarks (MM-BR-307): CtDt, WarehouseId and Lines may be left out (null), or
/// must be the saved ones. UpdatedAt is required on a change.
/// </summary>
public sealed record SaveStockCountRequest(
    DateOnly? CtDt, long? WarehouseId, string? Remarks, IReadOnlyList<SaveStockCountLineRequest>? Lines, DateTimeOffset? UpdatedAt = null);

/// <summary>
/// One line: the count qty of the item at a Location and Lot. LocationId null is Location '*' (MM-BR-713). LotId or LotNo names
/// a Lot of the item, neither is Lot '*' (MM-BR-363); stock found with no Lot on record is counted under '*' (MM-BR-358).
/// </summary>
public sealed record SaveStockCountLineRequest(long? ItemId, decimal? NewQty, long? LocationId = null, long? LotId = null, string? LotNo = null);
