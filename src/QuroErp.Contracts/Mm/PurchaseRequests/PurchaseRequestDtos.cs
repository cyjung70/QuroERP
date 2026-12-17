namespace QuroErp.Contracts.Mm.PurchaseRequests;

/// <summary>Purchase request API routes (MM-UC-031).</summary>
public static class PurchaseRequestRoutes
{
    /// <summary>GET list (query <see cref="PurchaseRequestSearchQuery"/>), POST new request; GET, PUT, DELETE {Base}/{id}.</summary>
    public const string Base = "api/mm/purchase-requests";

    /// <summary>POST {Base}/{id}/close and reopen with <see cref="PurchaseRequestActionRequest"/> (MM-BR-553).</summary>
    public const string Close = "close";
    public const string Reopen = "reopen";

    /// <summary>Most rows the list returns, newest first.</summary>
    public const int MaxListSize = 200;
}

/// <summary>
/// List conditions; all optional. RequestNo matches the start of the number; FromDt and ToDt bound the request date; Status is
/// OP, PO or CL.
/// </summary>
public sealed record PurchaseRequestSearchQuery(string? RequestNo, long? RequesterId, DateOnly? FromDt, DateOnly? ToDt, string? Status);

public sealed record PurchaseRequestSummaryDto(
    long Id, string RequestNo, string Status, long RequesterId, string? RequesterName, DateOnly RequestDt, DateOnly NeedDt,
    int LineCount);

/// <summary>
/// One purchase request. Status is OP (nothing ordered), PO (some or all ordered) or CL (closed by the user), MM-BR-553.
/// RequesterName is the user's name, else the user id.
/// </summary>
public sealed record PurchaseRequestDto(
    long Id,
    string RequestNo,
    string Status,
    long RequesterId,
    string? RequesterName,
    DateOnly RequestDt,
    DateOnly NeedDt,
    string? Remarks,
    IReadOnlyList<PurchaseRequestLineDto> Lines,
    DateTimeOffset UpdatedAt,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    string UpdatedBy);

/// <summary>
/// One line. OrderedQty is the quantity of the linked purchase order lines, cancelled orders left out (MM-BR-555); RemainingQty =
/// Qty − OrderedQty. VendorId is the wished vendor, null for any (MM-BR-554).
/// </summary>
public sealed record PurchaseRequestLineDto(
    long Id,
    int Seq,
    long ItemId,
    string? ItemCd,
    string? ItemName,
    string? Unit,
    decimal Qty,
    long WarehouseId,
    string? WarehouseName,
    long? VendorId,
    string? VendorName,
    decimal OrderedQty,
    decimal RemainingQty);

/// <summary>
/// New or changed purchase request (MM-BR-551). There is no requester input: a new request's requester is the signed-in user who
/// saves it and a change keeps the stored requester. Lines are the whole list in screen order: lines left out are deleted, lines
/// without Id are added. UpdatedAt is required on PUT. Status and ordered quantities are not input: purchase orders set them
/// (MM-BR-553, MM-BR-555).
/// </summary>
public sealed record SavePurchaseRequestRequest
{
    public DateOnly RequestDt { get; init; }

    public DateOnly? NeedDt { get; init; }

    public string? Remarks { get; init; }

    public IReadOnlyList<SavePurchaseRequestLineRequest> Lines { get; init; } = [];

    public DateTimeOffset? UpdatedAt { get; init; }
}

/// <summary>One line. Qty is above 0; VendorId is the wished vendor, null for any (MM-BR-551, MM-BR-554).</summary>
public sealed record SavePurchaseRequestLineRequest
{
    public long? Id { get; init; }

    public long ItemId { get; init; }

    public decimal Qty { get; init; }

    public long WarehouseId { get; init; }

    public long? VendorId { get; init; }
}

/// <summary>Close or reopen. UpdatedAt must equal the stored value.</summary>
public sealed record PurchaseRequestActionRequest(DateTimeOffset UpdatedAt);

/// <summary>
/// A request line the purchase order can take ("요청 가져오기", MM-BR-554): its request is not closed, RemainingQty = Qty −
/// OrderedQty is above 0, and its wished vendor is the order's vendor or empty. The order line takes the item, at most the
/// remaining quantity and the warehouse, and links PurchaseRequestLineId.
/// </summary>
public sealed record OpenPurchaseRequestLineDto(
    long PurchaseRequestLineId,
    long PurchaseRequestId,
    string RequestNo,
    int Seq,
    DateOnly RequestDt,
    DateOnly NeedDt,
    string? RequesterName,
    long ItemId,
    string? ItemCd,
    string? ItemName,
    string? Unit,
    decimal Qty,
    decimal OrderedQty,
    decimal RemainingQty,
    long WarehouseId,
    string? WarehouseName,
    long? VendorId);
