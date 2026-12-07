namespace QuroErp.Contracts.Mm.UnplannedReceipts;

/// <summary>Unplanned receipt API routes (MM-UC-005).</summary>
public static class UnplannedReceiptRoutes
{
    /// <summary>
    /// GET ?from=&amp;to=&amp;urNo=&amp;warehouseId=&amp;dept= : receipts, newest first, for any signed-in user. POST: a new receipt.
    /// </summary>
    public const string Base = "api/mm/unplanned-receipts";

    /// <summary>GET one receipt with its lines, PUT a change (updatedAt required), DELETE ?updatedAt=.</summary>
    public const string ById = Base + "/{id:long}";

    /// <summary>
    /// POST with a multipart "file" and ?warehouseId= : lines of a line file (MM-BR-209~211), or the error rows. Nothing is saved.
    /// </summary>
    public const string LineFile = Base + "/line-file";

    /// <summary>Multipart field of the line file.</summary>
    public const string LineFileFormField = "file";

    /// <summary>The most rows a list returns.</summary>
    public const int MaxListSize = 1000;
}

/// <summary>Receipt list conditions; every condition is optional.</summary>
public sealed class UnplannedReceiptSearchQuery
{
    /// <summary>Receipt date from, inclusive.</summary>
    public DateOnly? From { get; init; }

    /// <summary>Receipt date to, inclusive.</summary>
    public DateOnly? To { get; init; }

    /// <summary>Start of the receipt number.</summary>
    public string? UrNo { get; init; }

    /// <summary>The header warehouse.</summary>
    public long? WarehouseId { get; init; }

    /// <summary>A DEPARTMENT code.</summary>
    public string? Dept { get; init; }
}

/// <summary>One receipt in the list. TotAmt is the sum of its line amounts.</summary>
public sealed record UnplannedReceiptSummaryDto(
    long Id, string UrNo, DateOnly UrDt, string? Dept, string? Requestor, string? Remarks, long WarehouseId, string WarehouseCode,
    int LineCount, decimal TotAmt, DateTimeOffset UpdatedAt);

/// <summary>
/// One line: UrQty of the item came into its warehouse, Location and Lot for UrAmt (0 is a free receipt, MM-BR-203). A Kit line keeps
/// Location and Lot '*' (its components are received, MM-BR-007). OnHandQty is the item's stock in the line warehouse now.
/// </summary>
public sealed record UnplannedReceiptLineDto(
    long Id, int Seq, long ItemId, string ItemCd, string? ItemName, string? Unit, long WarehouseId, string WarehouseCode,
    long LocationId, string LocationCode, long LotId, string LotNo, decimal UrQty, decimal UrAmt, decimal OnHandQty);

/// <summary>A receipt: the header, its lines in seq order and its audit fields.</summary>
public sealed record UnplannedReceiptDto(
    long Id, string UrNo, DateOnly UrDt, string? Dept, string? Requestor, string? Remarks, long WarehouseId, string WarehouseCode,
    decimal TotAmt, IReadOnlyList<UnplannedReceiptLineDto> Lines, DateTimeOffset UpdatedAt, DateTimeOffset CreatedAt, string CreatedBy,
    string UpdatedBy);

/// <summary>
/// A new receipt or a change. UrDt null is today on a new receipt, the saved date on a change. Dept (a DEPARTMENT code) and Requestor are required. WarehouseId null is the user's
/// default warehouse on a new receipt, the saved one on a change. Lines with an id are saved lines that must come back unchanged
/// (MM-BR-206); saved lines left out are deleted, and lines without an id are added. UpdatedAt is required on a change.
/// </summary>
public sealed record SaveUnplannedReceiptRequest(
    DateOnly? UrDt, string? Dept, string? Requestor, string? Remarks, long? WarehouseId,
    IReadOnlyList<SaveUnplannedReceiptLineRequest>? Lines, DateTimeOffset? UpdatedAt = null);

/// <summary>
/// One line. WarehouseId null is the header warehouse (MM-BR-703). LocationId null is Location '*' (MM-BR-713). LotId or LotNo names a
/// Lot the item already has; neither is Lot '*' (MM-BR-363, MM-BR-365).
/// </summary>
public sealed record SaveUnplannedReceiptLineRequest(
    long? Id, long? ItemId, decimal? UrQty, decimal? UrAmt, long? WarehouseId = null, long? LocationId = null, long? LotId = null,
    string? LotNo = null);

/// <summary>The header warehouse the file lines take (MM-BR-211).</summary>
public sealed class UnplannedReceiptLineFileQuery
{
    public long? WarehouseId { get; init; }
}

/// <summary>A line read from a file, to add to the grid (MM-BR-211): the item, qty, amount and the header warehouse.</summary>
public sealed record UnplannedReceiptFileLineDto(
    int LineNo, long ItemId, string ItemCd, string? ItemName, string? Unit, decimal UrQty, decimal UrAmt, long? WarehouseId);

/// <summary>A file row that cannot be used: line number, the row as read and the reason (FORMAT, QTY, AMOUNT, NOT_FOUND, NOT_IN_USE, NOT_STOCK).</summary>
public sealed record UnplannedReceiptLineFileErrorDto(int LineNo, string Value, string Reason);

/// <summary>
/// Lines to add to the grid in file order, or the error rows and no lines (MM-BR-210, the screen shows MM-E-210). Nothing is saved
/// (MM-BR-211).
/// </summary>
public sealed record UnplannedReceiptLineFileResult(
    IReadOnlyList<UnplannedReceiptFileLineDto> Lines, IReadOnlyList<UnplannedReceiptLineFileErrorDto> Errors);
