namespace QuroErp.Contracts.Mm.UnplannedReceipts;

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
