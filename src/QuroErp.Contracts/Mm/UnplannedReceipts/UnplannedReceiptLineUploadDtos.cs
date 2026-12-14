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
/// A file row that cannot be used. Row is the file line number from 1 (the file has no heading). Column is the key of the wrong
/// value (itemCd, urQty, urAmt), null when no single column is wrong, e.g. a row without three columns. Value is the text read
/// from that column, or the whole row when Column is null. Reason is FORMAT, QTY, AMOUNT, NOT_FOUND, NOT_IN_USE or NOT_STOCK.
/// </summary>
public sealed record UnplannedReceiptUploadErrorDto(int Row, string? Column, string Value, string Reason);

/// <summary>
/// The check of a line file (api.md upload "check only"): RowCount is the number of data rows (blank lines not counted). Lines are
/// the lines to add to the grid in file order, or none when any row is wrong; then Errors lists the wrong rows and Code is MM-E-210
/// (MM-BR-210), else Errors is empty and Code null. Nothing is saved (MM-BR-211).
/// </summary>
public sealed record UnplannedReceiptLineUploadResult(
    int RowCount, IReadOnlyList<UnplannedReceiptUploadLineDto> Lines, IReadOnlyList<UnplannedReceiptUploadErrorDto> Errors, string? Code);
