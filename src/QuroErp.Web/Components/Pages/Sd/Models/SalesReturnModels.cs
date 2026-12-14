using System.Globalization;
using QuroErp.Contracts.Sd.SalesReturns;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// Sales return header on the sales return screen (SD-UC-052). <see cref="SalesReturnDto"/> is immutable, so the frame binds to
/// this. The shipment is bound by its number; the customer and currency follow it (SD-BR-551). The header warehouse is the default
/// of the line warehouses (MM-BR-703): it is a screen value only, the API saves the line warehouses.
/// </summary>
public sealed class SalesReturnHeader
{
    public const int ReasonCount = 8;

    public long Id { get; set; }
    public string? ReturnNo { get; set; }
    public string? Status { get; set; }
    public long? ShipmentId { get; set; }
    public string? ShipNo { get; set; }
    public long? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public string? CurrencyCode { get; set; }
    public DateOnly? ReturnDt { get; set; }
    public DateOnly? VoidDt { get; set; }
    public string? DefaultWarehouseCode { get; set; }
    public string? Remarks { get; set; }

    /// <summary>The eight Credit Memo reasons (SD-BR-560, SD-BR-208).</summary>
    public bool CmReason01 { get; set; }
    public bool CmReason02 { get; set; }
    public bool CmReason03 { get; set; }
    public bool CmReason04 { get; set; }
    public bool CmReason05 { get; set; }
    public bool CmReason06 { get; set; }
    public bool CmReason07 { get; set; }
    public bool CmReason08 { get; set; }

    /// <summary>The Credit Memo the save made, empty without a Credit qty (SD-BR-557).</summary>
    public string? CreditMemoNo { get; set; }

    /// <summary>The open balance of the Credit Memo, shown positive as on the Credit Memo screen (SD-BR-201).</summary>
    public decimal? CreditMemoBalAmt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    public bool IsSaved => Id != 0;

    public IReadOnlyList<bool> Reasons =>
        [CmReason01, CmReason02, CmReason03, CmReason04, CmReason05, CmReason06, CmReason07, CmReason08];

    /// <summary>The property name of reason index (0-based).</summary>
    public static string ReasonField(int index) => "CmReason" + (index + 1).ToString("00", CultureInfo.InvariantCulture);

    public QuroAudit ToAudit() => new(CreatedBy, CreatedAt, UpdatedBy, UpdatedAt);

    /// <summary>A row of the find dialog.</summary>
    public static SalesReturnHeader From(SalesReturnSummaryDto r) => new()
    {
        Id = r.SalesReturnId,
        ReturnNo = r.ReturnNo,
        ReturnDt = r.ReturnDt,
        CustomerId = r.CustomerId,
        CustomerName = r.CustomerName,
        ShipNo = r.ShipNo,
        Status = r.Status,
        CreditMemoNo = r.CreditMemoNo,
    };

    /// <summary>The saved return; its header warehouse shows the warehouse of its first line.</summary>
    public static SalesReturnHeader From(SalesReturnDto r)
    {
        bool Reason(int index) => index < r.Reasons.Count && r.Reasons[index];
        return new SalesReturnHeader
        {
            Id = r.SalesReturnId,
            ReturnNo = r.ReturnNo,
            Status = r.Status,
            ShipmentId = r.ShipmentId,
            ShipNo = r.ShipNo,
            CustomerId = r.CustomerId,
            CustomerName = r.CustomerName,
            ReturnDt = r.ReturnDt,
            VoidDt = r.VoidDt,
            DefaultWarehouseCode = r.Lines.OrderBy(l => l.Seq).FirstOrDefault()?.WarehouseCode,
            Remarks = r.Remarks,
            CmReason01 = Reason(0),
            CmReason02 = Reason(1),
            CmReason03 = Reason(2),
            CmReason04 = Reason(3),
            CmReason05 = Reason(4),
            CmReason06 = Reason(5),
            CmReason07 = Reason(6),
            CmReason08 = Reason(7),
            CreditMemoNo = r.CreditMemo?.CmNo,
            CreditMemoBalAmt = r.CreditMemo?.BalAmt,
            UpdatedAt = r.UpdatedAt,
            CreatedAt = r.CreatedAt,
            CreatedBy = r.CreatedBy,
            UpdatedBy = r.UpdatedBy,
        };
    }

    /// <summary>
    /// The save request: the lines with a return qty above 0, in screen order (a line left at 0 is not returned). The return date
    /// is today when empty.
    /// </summary>
    public SaveSalesReturnRequest ToRequest(IEnumerable<SalesReturnLine> lines) => new(
        ShipmentId ?? 0,
        ReturnDt,
        [.. Reasons],
        string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim(),
        [.. lines.Where(l => l.ReturnQty is > 0).Select(l => l.ToRequest())]);
}

/// <summary>
/// A line of the sales return grid (sd.sales-return.entry): one stock item line of the shipment (SD-BR-553). The stock comes back
/// to the line warehouse (default = the shipment line's, SD-BR-555) at the shipment's issue cost. A lot-managed line takes a Lot:
/// empty is the shipment line's Lot (MM-BR-359, MM-BR-353); a line of an item without lot management stays '*' (MM-BR-363). The
/// returnable and unbilled qty come with a new line; the unbilled and Credit split and the cost come back with the saved return
/// (SD-BR-556).
/// </summary>
public sealed class SalesReturnLine
{
    public const string NoLot = "*";

    public long Id { get; set; }
    public int? Seq { get; set; }
    public long ShipmentLineId { get; set; }
    public int? ShipSeq { get; set; }
    public long? ItemId { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public string? Unit { get; set; }
    public long? WarehouseId { get; set; }
    public string? WarehouseCode { get; set; }
    public string? LocationCode { get; set; }
    public string? LotNo { get; set; }
    public bool LotManaged { get; set; }
    public decimal? ShipQty { get; set; }
    public decimal? ReturnedQty { get; set; }
    public decimal? ReturnableQty { get; set; }
    public decimal? UnbilledQty { get; set; }
    public decimal? ReturnQty { get; set; }
    public decimal? CreditQty { get; set; }
    public decimal? CostPrc { get; set; }
    public decimal? Amt { get; set; }

    public bool IsSaved => Id != 0;

    /// <summary>The Lot cell takes a value only on a new line of a lot-managed item (MM-BR-363).</summary>
    public bool IsCellLocked(string field) =>
        string.Equals(field, nameof(LotNo), StringComparison.OrdinalIgnoreCase) && (IsSaved || !LotManaged);

    /// <summary>A shipment line the return can take; nothing is returned until a qty is entered.</summary>
    public static SalesReturnLine From(SalesReturnableLineDto l) => new()
    {
        ShipmentLineId = l.ShipmentLineId,
        ShipSeq = l.ShipSeq,
        ItemId = l.ItemId,
        ItemCd = l.ItemCd,
        ItemName = l.ItemName,
        Unit = l.Unit,
        WarehouseId = l.WarehouseId,
        WarehouseCode = l.WarehouseCode,
        LotNo = l.LotManaged ? l.LotNo : NoLot,
        LotManaged = l.LotManaged,
        ShipQty = l.ShipQty,
        ReturnedQty = l.ReturnedQty,
        ReturnableQty = l.ReturnableQty,
        UnbilledQty = l.UnbilledQty,
        ReturnQty = 0m,
    };

    /// <summary>A saved line; its amount is the qty at the issue cost.</summary>
    public static SalesReturnLine From(SalesReturnLineDto l) => new()
    {
        Id = l.Id,
        Seq = l.Seq,
        ShipmentLineId = l.ShipmentLineId,
        ShipSeq = l.ShipSeq,
        ItemId = l.ItemId,
        ItemCd = l.ItemCd,
        ItemName = l.ItemName,
        Unit = l.Unit,
        WarehouseId = l.WarehouseId,
        WarehouseCode = l.WarehouseCode,
        LocationCode = l.LocationCode,
        LotNo = l.LotNo,
        LotManaged = l.LotNo is { } lot && lot != NoLot,
        ReturnQty = l.ReturnQty,
        UnbilledQty = l.UnbilledQty,
        CreditQty = l.CreditQty,
        CostPrc = l.CostPrc,
        Amt = l.ReturnQty * l.CostPrc,
    };

    /// <summary>
    /// The line of the save; the API checks the qty against the returnable qty (SD-BR-553). An empty Lot of a lot-managed line is
    /// sent as null, which is the shipment line's Lot (MM-BR-359); a line without lot management sends no Lot.
    /// </summary>
    public SaveSalesReturnLineRequest ToRequest() => new(
        ShipmentLineId, WarehouseId, ReturnQty ?? 0m, LotManaged && !string.IsNullOrWhiteSpace(LotNo) ? LotNo.Trim().ToUpperInvariant() : null);
}

/// <summary>Return statuses (SD-BR-559) and their chips and commands.</summary>
public static class SalesReturnStatus
{
    public const string Open = "OP";
    public const string Void = "VO";

    public static IReadOnlyList<string> All { get; } = [Open, Void];

    /// <summary>A saved return is a posted receipt of stock (ok); a void one is danger.</summary>
    public static ChipKind ChipOf(string? status) => status == Void ? ChipKind.Danger : ChipKind.Ok;

    /// <summary>A new return only: a saved one is never changed (SD-BR-559).</summary>
    public static bool CanSave(SalesReturnHeader r) => !r.IsSaved;

    /// <summary>A saved open return; an applied Credit Memo is refused by the API (409 SD-E-559).</summary>
    public static bool CanVoid(SalesReturnHeader r) => r.IsSaved && r.Status == Open;
}
