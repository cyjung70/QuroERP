using QuroErp.Contracts.Mm.VendorReturns;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// Vendor return header on the vendor return screen (MM-UC-033). <see cref="VendorReturnDto"/> is immutable, so the frame binds to
/// this. The receipt is bound by its number; the vendor follows it (MM-BR-781). The header warehouse is the default of the line
/// warehouses (MM-BR-703): it is a screen value only, the API saves the line warehouses.
/// </summary>
public sealed class VendorReturnHeader
{
    public long Id { get; set; }
    public string? ReturnNo { get; set; }
    public string? Status { get; set; }
    public long? GoodsReceiptId { get; set; }
    public string? GrNo { get; set; }
    public long? VendorId { get; set; }
    public string? VendorName { get; set; }
    public DateOnly? ReturnDt { get; set; }
    public DateOnly? VoidDt { get; set; }
    public string? DefaultWarehouseCode { get; set; }
    public string? Remarks { get; set; }

    /// <summary>The Debit Memo the save made, empty without a Debit qty (MM-BR-786, MM-BR-787).</summary>
    public string? DebitMemoNo { get; set; }

    /// <summary>The open (negative) balance of the Debit Memo; a payment clears it (MM-BR-788).</summary>
    public decimal? DebitMemoBalAmt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    public bool IsSaved => Id != 0;

    public QuroAudit ToAudit() => new(CreatedBy, CreatedAt, UpdatedBy, UpdatedAt);

    /// <summary>A row of the find dialog.</summary>
    public static VendorReturnHeader From(VendorReturnSummaryDto r) => new()
    {
        Id = r.VendorReturnId,
        ReturnNo = r.ReturnNo,
        ReturnDt = r.ReturnDt,
        VendorId = r.VendorId,
        VendorName = r.VendorName,
        GrNo = r.GrNo,
        Status = r.Status,
        DebitMemoNo = r.DebitMemoNo,
    };

    /// <summary>The saved return; its header warehouse shows the warehouse of its first line.</summary>
    public static VendorReturnHeader From(VendorReturnDto r) => new()
    {
        Id = r.VendorReturnId,
        ReturnNo = r.ReturnNo,
        Status = r.Status,
        GoodsReceiptId = r.GoodsReceiptId,
        GrNo = r.GrNo,
        VendorId = r.VendorId,
        VendorName = r.VendorName,
        ReturnDt = r.ReturnDt,
        VoidDt = r.VoidDt,
        DefaultWarehouseCode = r.Lines.OrderBy(l => l.Seq).FirstOrDefault()?.WarehouseCode,
        Remarks = r.Remarks,
        DebitMemoNo = r.DebitMemo?.InvoiceNo,
        DebitMemoBalAmt = r.DebitMemo?.BalAmt,
        UpdatedAt = r.UpdatedAt,
        CreatedAt = r.CreatedAt,
        CreatedBy = r.CreatedBy,
        UpdatedBy = r.UpdatedBy,
    };

    /// <summary>
    /// The save request: the lines with a return qty above 0, in screen order (a line left at 0 is not returned). The return date
    /// is today when empty.
    /// </summary>
    public SaveVendorReturnRequest ToRequest(IEnumerable<VendorReturnLine> lines) => new(
        GoodsReceiptId ?? 0,
        ReturnDt,
        string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim(),
        [.. lines.Where(l => l.ReturnQty is > 0).Select(l => l.ToRequest())]);
}

/// <summary>
/// A line of the vendor return grid (mm.vendor-return.entry): one inventory item line of the receipt (MM-BR-783). The stock leaves
/// the line warehouse (default = the receipt line's) with the receipt line's Lot at the receipt cost; the Lot can't change
/// (MM-BR-785). The returnable and uninvoiced qty come with a new line; the Debit qty and cost come back with the saved return
/// (MM-BR-786).
/// </summary>
public sealed class VendorReturnLine
{
    public long Id { get; set; }
    public int? Seq { get; set; }
    public long GoodsReceiptLineId { get; set; }
    public int? GrSeq { get; set; }
    public long? ItemId { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public string? Unit { get; set; }
    public long? WarehouseId { get; set; }
    public string? WarehouseCode { get; set; }
    public string? LotNo { get; set; }
    public decimal? GrQty { get; set; }
    public decimal? ReturnableQty { get; set; }
    public decimal? UninvoicedQty { get; set; }
    public decimal? ReturnQty { get; set; }
    public decimal? DebitQty { get; set; }
    public decimal? CostPrc { get; set; }
    public decimal? Amt { get; set; }

    public bool IsSaved => Id != 0;

    /// <summary>A receipt line the return can take; nothing is returned until a qty is entered.</summary>
    public static VendorReturnLine From(ReturnableLineDto l) => new()
    {
        GoodsReceiptLineId = l.GoodsReceiptLineId,
        GrSeq = l.GrSeq,
        ItemId = l.ItemId,
        ItemCd = l.ItemCd,
        ItemName = l.ItemName,
        Unit = l.Unit,
        WarehouseId = l.WarehouseId,
        WarehouseCode = l.WarehouseCode,
        LotNo = l.LotNo,
        GrQty = l.GrQty,
        ReturnableQty = l.ReturnableQty,
        UninvoicedQty = l.UninvoicedQty,
        ReturnQty = 0m,
    };

    /// <summary>A saved line; its amount is the qty at the receipt cost.</summary>
    public static VendorReturnLine From(VendorReturnLineDto l) => new()
    {
        Id = l.Id,
        Seq = l.Seq,
        GoodsReceiptLineId = l.GoodsReceiptLineId,
        GrSeq = l.GrSeq,
        ItemId = l.ItemId,
        ItemCd = l.ItemCd,
        ItemName = l.ItemName,
        Unit = l.Unit,
        WarehouseId = l.WarehouseId,
        WarehouseCode = l.WarehouseCode,
        LotNo = l.LotNo,
        ReturnQty = l.ReturnQty,
        DebitQty = l.DebitQty,
        CostPrc = l.CostPrc,
        Amt = l.ReturnQty * l.CostPrc,
    };

    /// <summary>The line of the save; the API checks the qty against the returnable qty (MM-BR-783).</summary>
    public SaveVendorReturnLineRequest ToRequest() => new(GoodsReceiptLineId, WarehouseId, ReturnQty ?? 0m);
}

/// <summary>Return statuses (MM-BR-789) and their chips and commands.</summary>
public static class VendorReturnStatus
{
    public const string Open = "OP";
    public const string Void = "VO";

    public static IReadOnlyList<string> All { get; } = [Open, Void];

    /// <summary>A saved return is a posted issue (ok); a void one is danger.</summary>
    public static ChipKind ChipOf(string? status) => status == Void ? ChipKind.Danger : ChipKind.Ok;

    /// <summary>A new return only: a saved one is never changed (MM-BR-789).</summary>
    public static bool CanSave(VendorReturnHeader r) => !r.IsSaved;

    /// <summary>A saved open return; a Debit Memo a payment cleared is refused by the API (409 MM-E-789).</summary>
    public static bool CanVoid(VendorReturnHeader r) => r.IsSaved && r.Status == Open;
}
