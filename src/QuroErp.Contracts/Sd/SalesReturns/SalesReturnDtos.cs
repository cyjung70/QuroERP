namespace QuroErp.Contracts.Sd.SalesReturns;

/// <summary>Sales return API routes (SD-UC-052).</summary>
public static class SalesReturnRoutes
{
    /// <summary>GET list (query <see cref="SalesReturnSearchQuery"/>), POST new return; GET {Base}/{id}.</summary>
    public const string Base = "api/sd/sales-returns";

    /// <summary>GET {Base}/returnable-lines?shipmentId: stock item lines of the shipment (SD-BR-553, SD-BR-556).</summary>
    public const string ReturnableLines = "returnable-lines";

    /// <summary>POST {Base}/{id}/void (SD-BR-559).</summary>
    public const string Void = "void";

    /// <summary>Most rows the list returns, newest first.</summary>
    public const int MaxListSize = 200;
}

/// <summary>List conditions; all optional.</summary>
/// <param name="Status">OP or VO (SD-BR-559).</param>
public sealed record SalesReturnSearchQuery(long? CustomerId = null, DateOnly? From = null, DateOnly? To = null, string? Status = null);

/// <param name="Status">OP or VO (SD-BR-559).</param>
/// <param name="CreditMemoNo">The CM number of the Credit Memo the return made, null without one (SD-BR-557).</param>
public sealed record SalesReturnSummaryDto(
    long SalesReturnId, string ReturnNo, DateOnly ReturnDt, long CustomerId, string? CustomerName, string ShipNo, string Status,
    string? CreditMemoNo);

/// <summary>One sales return with its lines and the Credit Memo it made (SD-UC-052).</summary>
/// <param name="Status">OP or VO (SD-BR-559).</param>
/// <param name="VoidDt">The void date, the date of the RT reversals (SD-BR-559).</param>
/// <param name="Reasons">The eight Credit Memo reasons (SD-BR-560, SD-BR-208).</param>
/// <param name="CreditMemo">Null when no line had a Credit qty (SD-BR-557).</param>
public sealed record SalesReturnDto(
    long SalesReturnId,
    string ReturnNo,
    long ShipmentId,
    string ShipNo,
    long CustomerId,
    string? CustomerName,
    DateOnly ReturnDt,
    string Status,
    DateOnly? VoidDt,
    IReadOnlyList<bool> Reasons,
    string? Remarks,
    IReadOnlyList<SalesReturnLineDto> Lines,
    SalesReturnCreditMemoDto? CreditMemo,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt,
    string? CreatedBy,
    string? UpdatedBy);

/// <param name="LotNo">The lot the stock came back to (MM-BR-359).</param>
/// <param name="UnbilledQty">The part of ReturnQty taken off the qty left to bill (SD-BR-556).</param>
/// <param name="CreditQty">The part of ReturnQty given back on the Credit Memo (SD-BR-556, SD-BR-557).</param>
/// <param name="CostPrc">The cost the stock came back at, the shipment's issue cost in the base currency (SD-BR-555).</param>
public sealed record SalesReturnLineDto(
    long Id, int Seq, long ShipmentLineId, int ShipSeq, long ItemId, string? ItemCd, string? ItemName, string? Unit, long WarehouseId,
    string? WarehouseCode, string? LocationCode, string? LotNo, decimal ReturnQty, decimal UnbilledQty, decimal CreditQty, decimal CostPrc);

/// <summary>The Credit Memo of a return, amounts shown positive as on the Credit Memo screen (SD-BR-201, SD-BR-557).</summary>
/// <param name="Status">OP, PA, CL or VO (SD-BR-204).</param>
public sealed record SalesReturnCreditMemoDto(long Id, string CmNo, string Status, decimal TotAmt, decimal BalAmt);

/// <summary>
/// A shipment line a return can take (SD-BR-553): ReturnableQty = ShipQty − ReturnedQty, UnbilledQty = what is left to bill
/// (SD-BR-556), which a return takes first.
/// </summary>
public sealed record SalesReturnableLineDto(
    long ShipmentLineId, int ShipSeq, long ItemId, string? ItemCd, string? ItemName, string? Unit, long WarehouseId,
    string? WarehouseCode, string? LotNo, bool LotManaged, decimal ShipQty, decimal ReturnedQty, decimal ReturnableQty, decimal UnbilledQty);

/// <summary>A new return (SD-BR-551). ReturnDt null is today; lines name lines of the shipment.</summary>
/// <param name="Reasons">Up to eight Credit Memo reasons (SD-BR-560); missing ones are unchecked.</param>
public sealed record SaveSalesReturnRequest(
    long ShipmentId, DateOnly? ReturnDt, IReadOnlyList<bool>? Reasons, string? Remarks, IReadOnlyList<SaveSalesReturnLineRequest>? Lines);

/// <param name="WarehouseId">The warehouse the stock comes back to; null is the shipment line's (SD-BR-555).</param>
/// <param name="LotNo">The lot of a lot-managed item; null is the shipment line's lot (MM-BR-359).</param>
public sealed record SaveSalesReturnLineRequest(long ShipmentLineId, long? WarehouseId, decimal ReturnQty, string? LotNo = null);

/// <summary>The saved return and its Credit Memo, both null without a Credit qty (SD-BR-557).</summary>
public sealed record SalesReturnCreatedDto(long SalesReturnId, string ReturnNo, long? CreditMemoId, string? CreditMemoNo);

/// <summary>Void of a saved return; UpdatedAt is the value read (409 Common-E-004 when stale).</summary>
public sealed record VoidSalesReturnRequest(DateTimeOffset UpdatedAt);
