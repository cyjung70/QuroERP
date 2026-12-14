using System.Globalization;
using QuroErp.Contracts.Mm.PurchaseRequests;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>Purchase request statuses (MM-BR-553) and what the screen allows in each.</summary>
public static class PurchaseRequestStatus
{
    /// <summary>Nothing ordered yet.</summary>
    public const string Open = "OP";

    /// <summary>Some or all lines ordered.</summary>
    public const string Ordered = "PO";

    /// <summary>Closed by the user: nothing more can be taken.</summary>
    public const string Closed = "CL";

    /// <summary>The status chip (entry-frame.md 6): open is in progress, ordered is done, closed has no progress.</summary>
    public static ChipKind ChipOf(string? status) => status switch
    {
        Open => ChipKind.Brand,
        Ordered => ChipKind.Ok,
        _ => ChipKind.Neutral,
    };

    /// <summary>A closed request does not change (MM-BR-553, MM-BR-556); a new one can always be saved.</summary>
    public static bool CanSave(PurchaseRequestHeader request) => !request.IsSaved || request.Status != Closed;

    /// <summary>OP or PO → CL (MM-BR-553).</summary>
    public static bool CanClose(PurchaseRequestHeader request) => request.IsSaved && request.Status != Closed;

    /// <summary>CL → OP or PO (MM-BR-553).</summary>
    public static bool CanReopen(PurchaseRequestHeader request) => request.IsSaved && request.Status == Closed;

    /// <summary>A saved request that is not closed and has no ordered line (MM-BR-556).</summary>
    public static bool CanDelete(PurchaseRequestHeader request) => request.IsSaved && request.Status != Closed && !request.HasOrderedLines;
}

/// <summary>
/// Purchase request header on the purchase request screen (MM-UC-031). The requester is the signed-in user of a new request
/// (MM-BR-551); the request date and need date change while the request is not closed.
/// </summary>
public sealed class PurchaseRequestHeader
{
    public long Id { get; set; }
    public string? RequestNo { get; set; }
    public string? Status { get; set; }
    public long? RequesterId { get; set; }
    public string? RequesterName { get; set; }
    public DateOnly? RequestDt { get; set; }
    public DateOnly? NeedDt { get; set; }
    public string? Remarks { get; set; }
    public int LineCount { get; set; }

    /// <summary>A line of the stored request is ordered, so the request cannot be deleted (MM-BR-556).</summary>
    public bool HasOrderedLines { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    public bool IsSaved => Id != 0;

    public QuroAudit ToAudit() => new(CreatedBy, CreatedAt, UpdatedBy, UpdatedAt);

    /// <summary>A row of the find dialog.</summary>
    public static PurchaseRequestHeader From(PurchaseRequestSummaryDto request) => new()
    {
        Id = request.Id,
        RequestNo = request.RequestNo,
        Status = request.Status,
        RequesterId = request.RequesterId,
        RequesterName = request.RequesterName,
        RequestDt = request.RequestDt,
        NeedDt = request.NeedDt,
        LineCount = request.LineCount,
    };

    public static PurchaseRequestHeader From(PurchaseRequestDto request) => new()
    {
        Id = request.Id,
        RequestNo = request.RequestNo,
        Status = request.Status,
        RequesterId = request.RequesterId,
        RequesterName = request.RequesterName,
        RequestDt = request.RequestDt,
        NeedDt = request.NeedDt,
        Remarks = request.Remarks,
        LineCount = request.Lines.Count,
        HasOrderedLines = request.Lines.Any(l => l.OrderedQty > 0),
        UpdatedAt = request.UpdatedAt,
        CreatedAt = request.CreatedAt,
        CreatedBy = request.CreatedBy,
        UpdatedBy = request.UpdatedBy,
    };

    /// <summary>
    /// The header and every kept line in screen order: lines left out are deleted and lines without an id are added. A new request
    /// sends no requester, so the API takes the signed-in user (MM-BR-551); a saved one keeps its requester.
    /// </summary>
    public SavePurchaseRequestRequest ToRequest(bool isNew, IEnumerable<PurchaseRequestLine> lines) => new()
    {
        RequesterId = isNew ? null : RequesterId,
        RequestDt = RequestDt ?? default,
        NeedDt = NeedDt,
        Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim(),
        Lines = [.. lines.Select(l => l.ToRequest())],
        UpdatedAt = isNew ? null : UpdatedAt,
    };
}

/// <summary>
/// A line of the purchase request grid (mm.purchase-request.entry): the item (Inventory or Service, MM-BR-014), the qty, the
/// warehouse (default = the user's warehouse) and the wished vendor (empty = any, MM-BR-554). The ordered qty comes from the purchase
/// orders that took the line (MM-BR-555); an ordered line keeps its item and cannot be removed (MM-BR-556).
/// </summary>
public sealed class PurchaseRequestLine
{
    public long Id { get; set; }
    public int? Seq { get; set; }
    public long? ItemId { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public string? Unit { get; set; }
    public decimal? Qty { get; set; }
    public long? WarehouseId { get; set; }
    public string? WarehouseCode { get; set; }
    public long? VendorId { get; set; }
    public string? VendorName { get; set; }
    public decimal OrderedQty { get; set; }
    public decimal RemainingQty { get; set; }

    public bool IsSaved() => Id != 0;

    /// <summary>A purchase order took some of the line (MM-BR-555, MM-BR-556).</summary>
    public bool IsOrdered() => OrderedQty > 0;

    public static PurchaseRequestLine From(PurchaseRequestLineDto line, string? warehouseCode) => new()
    {
        Id = line.Id,
        Seq = line.Seq,
        ItemId = line.ItemId,
        ItemCd = line.ItemCd,
        ItemName = line.ItemName,
        Unit = line.Unit,
        Qty = line.Qty,
        WarehouseId = line.WarehouseId,
        WarehouseCode = warehouseCode ?? line.WarehouseName,
        VendorId = line.VendorId,
        VendorName = line.VendorName,
        OrderedQty = line.OrderedQty,
        RemainingQty = line.RemainingQty,
    };

    public SavePurchaseRequestLineRequest ToRequest() => new()
    {
        Id = IsSaved() ? Id : null,
        ItemId = ItemId ?? 0,
        Qty = Qty ?? 0m,
        WarehouseId = WarehouseId ?? 0,
        VendorId = string.IsNullOrWhiteSpace(VendorName) ? null : VendorId,
    };
}

/// <summary>Number formats of the line columns: MM qty decimals (BC-BR-421).</summary>
public static class PurchaseRequestFormats
{
    public static IReadOnlyDictionary<string, string> Of(int qtyDecimals) => new Dictionary<string, string>
    {
        ["qty"] = N(qtyDecimals),
        ["orderedQty"] = N(qtyDecimals),
        ["remainingQty"] = N(qtyDecimals),
    };

    private static string N(int decimals) => "N" + decimals.ToString(CultureInfo.InvariantCulture);
}
