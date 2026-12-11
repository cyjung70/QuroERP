namespace QuroErp.Contracts.Mm.UnplannedReceipts;

public static class UnplannedReceiptRoutes
{
    /// <summary>Unplanned receipts (MM-UC-023).</summary>
    public const string Base = "api/mm/unplanned-receipts";

    /// <summary>
    /// GET ?from=&amp;to=&amp;urNo=&amp;warehouseId=&amp;dept= on <see cref="Base"/>: receipts, newest first, for any signed-in user.
    /// POST: a new receipt. ById: GET one receipt with its lines, PUT a change (updatedAt required), DELETE ?updatedAt=.
    /// </summary>
    public const string ById = Base + "/{id:long}";

    /// <summary>The most rows a list returns.</summary>
    public const int MaxListSize = 1000;

    /// <summary>
    /// POST {Base}/line-uploads with a multipart "file" and <see cref="UnplannedReceiptLineUploadQuery"/>: lines of a line file
    /// (MM-BR-209~211).
    /// </summary>
    public const string LineUploads = "line-uploads";

    /// <summary>Multipart field of the line file.</summary>
    public const string LineUploadFormField = "file";
}

/// <summary>The header warehouse of the receipt the file adds to; every line gets it (MM-BR-211, MM-BR-703).</summary>
public sealed record UnplannedReceiptLineUploadQuery(long? WarehouseId);

/// <summary>A line to add to the grid: the item, the file quantity and amount, and the header warehouse.</summary>
public sealed record UnplannedReceiptUploadLineDto(
    int LineNo, long ItemId, string ItemCd, string? ItemName, string? ItemType, string? Unit, decimal UrQty, decimal UrAmt, long WarehouseId);

/// <summary>
/// A file row that cannot be used: line number, the row or item code as read and the reason (FORMAT, QTY, AMOUNT, NOT_FOUND,
/// NOT_IN_USE, NOT_STOCK).
/// </summary>
public sealed record UnplannedReceiptUploadErrorDto(int LineNo, string Value, string Reason);

/// <summary>
/// Lines to add to the grid in file order, or the error rows and no lines (MM-BR-210, the screen shows MM-E-210). Nothing is
/// saved (MM-BR-211).
/// </summary>
public sealed record UnplannedReceiptLineUploadResult(
    IReadOnlyList<UnplannedReceiptUploadLineDto> Lines, IReadOnlyList<UnplannedReceiptUploadErrorDto> Errors);
