using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.PurchaseOrders;

namespace QuroErp.Domain.Mm.PurchaseRequests;

/// <summary>String codes of mm_purchase_request.status (MM-BR-553).</summary>
public static class PurchaseRequestStatus
{
    /// <summary>OP: nothing ordered yet.</summary>
    public const string Open = "OP";

    /// <summary>PO: some or all quantity ordered.</summary>
    public const string Ordered = "PO";

    /// <summary>CL: closed by the user; the remaining quantity is not ordered any more.</summary>
    public const string Closed = "CL";
}

/// <summary>A request header as the user enters it, with the defaults applied (MM-BR-551).</summary>
public sealed record PurchaseRequestHeader(long RequesterId, DateOnly RequestDt, DateOnly? NeedDt, string? Remarks);

/// <summary>A request line as the user enters it. Id is null for a new line. VendorId is the wished vendor, null for any.</summary>
public sealed record PurchaseRequestLineInput(long? Id, long ItemId, decimal Qty, long WarehouseId, long? VendorId);

/// <summary>A saved request line as far as the change rules need it (MM-BR-556).</summary>
public sealed record PurchaseRequestStoredLine(long Id, int Seq, long ItemId, decimal OrderedQty);

/// <summary>A purchase order line linked to a request line: its quantity and its order's status (MM-BR-553, MM-BR-555).</summary>
public sealed record PurchaseRequestOrderLink(long RequestLineId, long PurchaseOrderId, decimal PoQty, string? PoStatus);

/// <summary>
/// What a purchase order save takes from one request line (MM-BR-554), summed over the order's lines that link it.
/// </summary>
/// <param name="Seq">The first order line that links the request line, for the message.</param>
/// <param name="RequestNo">The request's number, for the message.</param>
/// <param name="RequestSeq">The request line's seq, for the message.</param>
/// <param name="RequestStatus">The request's status.</param>
/// <param name="RequestVendorId">The wished vendor, null for any.</param>
/// <param name="RequestItemId">The request line's item.</param>
/// <param name="RequestQty">The request line's quantity.</param>
/// <param name="OrderedElsewhere">The quantity other orders already take, cancelled orders left out.</param>
/// <param name="LinkedBefore">The quantity this order took before the save.</param>
/// <param name="VendorId">The order's vendor.</param>
/// <param name="ItemIds">The items of the order lines that link it.</param>
/// <param name="Qty">The quantity the order lines take after the save.</param>
public sealed record PurchaseRequestImport(
    int Seq, string RequestNo, int RequestSeq, string RequestStatus, long? RequestVendorId, long RequestItemId, decimal RequestQty,
    decimal OrderedElsewhere, decimal LinkedBefore, long VendorId, IReadOnlyCollection<long> ItemIds, decimal Qty);

/// <summary>
/// Purchase request rules checked on the server (MM-UC-031, docs/business-rules/MM/purchase-request.md). Numbering is
/// DocumentNumberFormat.PurchaseRequest (MM-BR-552).
/// </summary>
public static class PurchaseRequestRules
{
    /// <summary>MM-BR-551. Args: line seq (0 is the header).</summary>
    public const string EntryCode = "MM-E-551";

    /// <summary>MM-BR-554. Args: request number, request line seq.</summary>
    public const string ImportCode = "MM-E-554";

    /// <summary>MM-BR-553, MM-BR-556. Arg: request number.</summary>
    public const string ChangeCode = "MM-E-556";

    /// <summary>
    /// MM-BR-551: a need date not before the request date, quantities above 0, purchasable items (MM-BR-014). Lines are numbered
    /// 1..n in the order given.
    /// </summary>
    /// <param name="itemTypes">bc_item.type of the items that exist.</param>
    /// <exception cref="DomainException">MM-E-551 with the line seq, 0 for the header.</exception>
    public static void Check(PurchaseRequestHeader header, IReadOnlyList<PurchaseRequestLineInput> lines, IReadOnlyDictionary<long, string> itemTypes)
    {
        if (header.NeedDt is not { } needDt || needDt < header.RequestDt)
        {
            throw new DomainException(EntryCode, 0);
        }
        foreach (var (line, seq) in lines.Select((l, i) => (l, i + 1)))
        {
            if (line.Qty <= 0 || !itemTypes.TryGetValue(line.ItemId, out var type) || !PoEntryRules.PurchasableItemTypes.Contains(type))
            {
                throw new DomainException(EntryCode, seq);
            }
        }
    }

    /// <summary>MM-BR-556: a closed request is not changed or deleted.</summary>
    /// <exception cref="DomainException">MM-E-556.</exception>
    public static void EnsureChangeable(string status, string requestNo)
    {
        if (status == PurchaseRequestStatus.Closed)
        {
            throw new DomainException(ChangeCode, requestNo);
        }
    }

    /// <summary>
    /// MM-BR-556: an ordered line stays, keeps its item and keeps at least its ordered quantity. Lines left out of
    /// <paramref name="lines"/> are deleted.
    /// </summary>
    /// <exception cref="DomainException">MM-E-556.</exception>
    public static void EnsureLineChanges(
        IReadOnlyList<PurchaseRequestStoredLine> stored, IReadOnlyList<PurchaseRequestLineInput> lines, string requestNo)
    {
        var kept = lines.Where(l => l.Id is not null).ToDictionary(l => l.Id!.Value);
        foreach (var line in stored.Where(s => s.OrderedQty > 0))
        {
            if (!kept.TryGetValue(line.Id, out var input) || input.ItemId != line.ItemId || input.Qty < line.OrderedQty)
            {
                throw new DomainException(ChangeCode, requestNo);
            }
        }
    }

    /// <summary>MM-BR-556: only a request that is not closed and has no ordered line is deleted.</summary>
    /// <exception cref="DomainException">MM-E-556.</exception>
    public static void EnsureDeletable(string status, IEnumerable<PurchaseRequestStoredLine> stored, string requestNo)
    {
        EnsureChangeable(status, requestNo);
        if (stored.Any(l => l.OrderedQty > 0))
        {
            throw new DomainException(ChangeCode, requestNo);
        }
    }

    /// <summary>MM-BR-553: closing is for a request that is not closed yet.</summary>
    /// <exception cref="DomainException">MM-E-556 when it is closed already.</exception>
    public static void EnsureClosable(string status, string requestNo) => EnsureChangeable(status, requestNo);

    /// <summary>MM-BR-553: only a closed request is reopened.</summary>
    /// <exception cref="DomainException">MM-E-556 when it is not closed.</exception>
    public static void EnsureReopenable(string status, string requestNo)
    {
        if (status != PurchaseRequestStatus.Closed)
        {
            throw new DomainException(ChangeCode, requestNo);
        }
    }

    /// <summary>MM-BR-555, MM-BR-553: the quantity of the linked order lines, cancelled (CN) orders left out.</summary>
    public static decimal OrderedQty(IEnumerable<PurchaseRequestOrderLink> links) =>
        links.Where(l => l.PoStatus != PoStatusCode.Cancelled).Sum(l => l.PoQty);

    /// <summary>
    /// MM-BR-553: a closed request stays closed; otherwise PO when anything is ordered, else OP. Reopening uses
    /// <paramref name="closed"/> false.
    /// </summary>
    public static string Status(bool closed, IEnumerable<decimal> orderedQtys) =>
        closed ? PurchaseRequestStatus.Closed
        : orderedQtys.Sum() > 0 ? PurchaseRequestStatus.Ordered
        : PurchaseRequestStatus.Open;

    /// <summary>MM-BR-554: the quantity an order may still take from a request line.</summary>
    public static decimal RemainingQty(decimal qty, decimal orderedQty) => qty - orderedQty;

    /// <summary>
    /// MM-BR-554: "요청 가져오기" lists a line when its request is not closed, something remains, and its wished vendor is the
    /// order's vendor or empty.
    /// </summary>
    public static bool IsImportable(string requestStatus, decimal qty, decimal orderedQty, long? requestVendorId, long vendorId) =>
        requestStatus != PurchaseRequestStatus.Closed && RemainingQty(qty, orderedQty) > 0
        && (requestVendorId is null || requestVendorId == vendorId);

    /// <summary>
    /// MM-BR-554: an order line linked to a request line keeps its item and its vendor (wished vendor or any), and the order lines
    /// that link it take at most what other orders left. A closed request gives no more than the order took before, so an order
    /// that already took from it can still be saved.
    /// </summary>
    /// <exception cref="DomainException">MM-E-554 with the request number and line seq.</exception>
    public static void EnsureImport(IEnumerable<PurchaseRequestImport> imports)
    {
        foreach (var i in imports.OrderBy(i => i.Seq))
        {
            var wrongVendor = i.RequestVendorId is { } vendor && vendor != i.VendorId;
            var wrongItem = i.ItemIds.Any(item => item != i.RequestItemId);
            var tooMuch = i.Qty > RemainingQty(i.RequestQty, i.OrderedElsewhere);
            var closed = i.RequestStatus == PurchaseRequestStatus.Closed && i.Qty > i.LinkedBefore;
            if (wrongVendor || wrongItem || tooMuch || closed)
            {
                throw new DomainException(ImportCode, i.RequestNo, i.RequestSeq);
            }
        }
    }
}
