namespace QuroErp.Contracts.Mm.VendorReturns;

/// <summary>Vendor return API routes (MM-UC-033).</summary>
public static class VendorReturnRoutes
{
    /// <summary>GET list (query <see cref="VendorReturnSearchQuery"/>), POST new return; GET {Base}/{id}.</summary>
    public const string Base = "api/mm/vendor-returns";

    /// <summary>GET {Base}/returnable-lines?goodsReceiptId: inventory item lines of the receipt (MM-BR-783, MM-BR-786).</summary>
    public const string ReturnableLines = "returnable-lines";

    /// <summary>POST {Base}/{id}/void (MM-BR-789).</summary>
    public const string Void = "void";

    /// <summary>Most rows the list returns, newest first.</summary>
    public const int MaxListSize = 200;
}

/// <summary>List conditions; all optional.</summary>
/// <param name="Status">OP or VO (MM-BR-789).</param>
public sealed record VendorReturnSearchQuery(long? VendorId = null, DateOnly? From = null, DateOnly? To = null, string? Status = null);

/// <param name="Status">OP or VO (MM-BR-789).</param>
/// <param name="DebitMemoNo">The VI number of the Debit Memo the return made, null without one (MM-BR-787).</param>
public sealed record VendorReturnSummaryDto(
    long VendorReturnId, string ReturnNo, DateOnly ReturnDt, long VendorId, string? VendorName, string GrNo, string Status,
    string? DebitMemoNo);

/// <summary>One vendor return with its lines and the Debit Memo it made (MM-UC-033).</summary>
/// <param name="Status">OP or VO (MM-BR-789).</param>
/// <param name="VoidDt">The void date, the date of the VR reversals (MM-BR-789).</param>
/// <param name="DebitMemo">Null when no line had a Debit qty (MM-BR-786).</param>
public sealed record VendorReturnDto(
    long VendorReturnId,
    string ReturnNo,
    long GoodsReceiptId,
    string GrNo,
    long VendorId,
    string? VendorName,
    DateOnly ReturnDt,
    string Status,
    DateOnly? VoidDt,
    string? Remarks,
    IReadOnlyList<VendorReturnLineDto> Lines,
    VendorReturnDebitMemoDto? DebitMemo,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt,
    string? CreatedBy,
    string? UpdatedBy);

/// <param name="LotNo">The receipt line's lot the stock left (MM-BR-785).</param>
/// <param name="DebitQty">The part of ReturnQty given back on the Debit Memo (MM-BR-786).</param>
/// <param name="CostPrc">The receipt cost the stock left at, in the base currency (MM-BR-785).</param>
public sealed record VendorReturnLineDto(
    long Id, int Seq, long GoodsReceiptLineId, int GrSeq, long ItemId, string? ItemCd, string? ItemName, string? Unit, long WarehouseId,
    string? WarehouseCode, string? LocationCode, string? LotNo, decimal ReturnQty, decimal DebitQty, decimal CostPrc);

/// <summary>The Debit Memo of a return: a negative supplier invoice (MM-BR-787).</summary>
public sealed record VendorReturnDebitMemoDto(long Id, string InvoiceNo, string Status, decimal TotAmt, decimal BalAmt);

/// <summary>
/// A receipt line a return can take (MM-BR-783): ReturnableQty = GrQty − ReturnedQty, UninvoicedQty = what no invoice matched
/// (MM-BR-753), which a return takes first (MM-BR-786).
/// </summary>
public sealed record ReturnableLineDto(
    long GoodsReceiptLineId, int GrSeq, long ItemId, string? ItemCd, string? ItemName, string? Unit, long WarehouseId,
    string? WarehouseCode, string? LotNo, decimal GrQty, decimal ReturnedQty, decimal ReturnableQty, decimal UninvoicedQty);

/// <summary>A new return (MM-BR-781). ReturnDt null is today; lines name receipt lines of the receipt.</summary>
public sealed record SaveVendorReturnRequest(
    long GoodsReceiptId, DateOnly? ReturnDt, string? Remarks, IReadOnlyList<SaveVendorReturnLineRequest> Lines);

/// <param name="WarehouseId">The warehouse the stock leaves; null is the receipt line's (MM-BR-785).</param>
public sealed record SaveVendorReturnLineRequest(long GoodsReceiptLineId, long? WarehouseId, decimal ReturnQty);

/// <summary>The saved return and its Debit Memo, both null without a Debit qty (MM-BR-787).</summary>
public sealed record VendorReturnCreatedDto(long VendorReturnId, string ReturnNo, long? DebitMemoId, string? DebitMemoNo);

/// <summary>Void of a saved return; UpdatedAt is the value read (409 Common-E-004 when stale).</summary>
public sealed record VoidVendorReturnRequest(DateTimeOffset UpdatedAt);
