using QuroErp.Contracts.Mm.Lots;
using QuroErp.Contracts.Mm.StockTransfers;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// Stock transfer header on the stock transfer screen (MM-UC-018). <see cref="StockTransferDto"/> is immutable, so the frame binds
/// to this. The two warehouses are bound by their codes; the page turns them into ids.
/// </summary>
public sealed class StockTransferHeader
{
    public long Id { get; set; }
    public string? TransferNo { get; set; }
    public string? MovType { get; set; }
    public DateOnly? TransferDt { get; set; }
    public string? FromWarehouseCode { get; set; }
    public string? ToWarehouseCode { get; set; }
    public string? Remarks { get; set; }
    public int LineCount { get; set; }
    public decimal Amt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }

    public bool IsSaved => Id != 0;

    /// <summary>The transfer API returns only the last change time (no user), so the footer shows that alone.</summary>
    public QuroAudit ToAudit() => new(null, null, null, UpdatedAt);

    /// <summary>A row of the find dialog: number, date, warehouses, line count and amount.</summary>
    public static StockTransferHeader From(StockTransferSummaryDto t) => new()
    {
        Id = t.Id,
        TransferNo = t.TransferNo,
        MovType = t.MovType,
        TransferDt = t.TransferDt,
        FromWarehouseCode = t.FromWarehouseCode,
        ToWarehouseCode = t.ToWarehouseCode,
        Remarks = t.Remarks,
        LineCount = t.LineCount,
        Amt = t.Amt,
        UpdatedAt = t.UpdatedAt,
    };

    /// <summary>
    /// The save request with the kept lines in screen order. A new transfer is always TR (MM-BR-705, MM-BR-715); a saved one keeps
    /// its type. A change sends every line again: the API reverses the transfer and saves the request (MM-BR-707).
    /// </summary>
    public SaveStockTransferRequest ToRequest(bool isNew, long? fromWarehouseId, long? toWarehouseId, IEnumerable<StockTransferLine> lines) =>
        new(
            isNew ? StockTransferStatus.WarehouseTransfer : MovType ?? StockTransferStatus.WarehouseTransfer,
            TransferDt ?? DateOnly.FromDateTime(DateTime.Today),
            fromWarehouseId,
            toWarehouseId,
            string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim(),
            [.. lines.Select(l => l.ToRequest())],
            isNew ? null : UpdatedAt);
}

/// <summary>
/// A line of the stock transfer grid (mm.stock-transfer.entry). Codes are shown; the ids are kept here. The line issues its Lot
/// from the sending Location and receives the same Lot at the receiving Location (MM-BR-357), at the moving average cost
/// (MM-BR-706). The Lot and sending Location default to the FIFO suggestion (MM-BR-716) and can be changed to another Lot with a
/// balance (MM-BR-355, MM-BR-362).
/// </summary>
public sealed class StockTransferLine
{
    /// <summary>The system Location and Lot (MM-BR-713, MM-BR-363).</summary>
    public const string System = "*";

    public long Id { get; set; }
    public int? Seq { get; set; }
    public long? ItemId { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public string? Unit { get; set; }
    public decimal? Qty { get; set; }
    public long? LotId { get; set; }
    public string? LotNo { get; set; }
    public long? FromLocationId { get; set; }
    public string? FromLocationCode { get; set; } = System;
    public long? ToLocationId { get; set; }
    public string? ToLocationCode { get; set; } = System;
    public long? PalletId { get; set; }
    public string? PalletNo { get; set; }
    public decimal? Prc { get; set; }
    public decimal? Amt { get; set; }

    /// <summary>The item's stock in the sending warehouse (read only).</summary>
    public decimal? FromOnHandQty { get; set; }

    /// <summary>The item keeps stock by Lot: the Lot cell takes one of its Lots with a balance (MM-BR-353, MM-BR-355).</summary>
    public bool LotManaged { get; set; }

    /// <summary>The item may keep stock on Locations other than '*' (MM-BR-713).</summary>
    public bool LocationManaged { get; set; }

    /// <summary>The Location and Lot came from the FIFO suggestion, so a new qty asks again (MM-BR-716).</summary>
    public bool Suggested { get; set; }

    public bool IsSaved => Id != 0;

    /// <summary>A Pallet moved whole (MM-BR-912): its item, Lot, sending Location and qty are the Pallet's.</summary>
    public bool IsPallet => PalletId is not null;

    /// <summary>The cells this line may not change (the grid passes the column id, e.g. lotNo).</summary>
    public bool IsCellLocked(string field) =>
        (IsPallet && (Is(field, nameof(ItemCd)) || Is(field, nameof(Qty)) || Is(field, nameof(LotNo)) || Is(field, nameof(FromLocationCode))))
        || (!LotManaged && Is(field, nameof(LotNo)))
        || (!LocationManaged && (Is(field, nameof(FromLocationCode)) || Is(field, nameof(ToLocationCode))));

    public static StockTransferLine From(StockTransferLineDto l) => new()
    {
        Id = l.Id,
        Seq = l.Seq,
        ItemId = l.ItemId,
        ItemCd = l.ItemCd,
        ItemName = l.ItemName,
        Unit = l.Unit,
        Qty = l.Qty,
        LotId = l.LotId,
        LotNo = l.LotNo,
        FromLocationId = l.FromLocationId,
        FromLocationCode = l.FromLocationCode,
        ToLocationId = l.ToLocationId,
        ToLocationCode = l.ToLocationCode,
        PalletId = l.PalletId,
        PalletNo = l.PalletNo,
        Prc = l.Prc,
        Amt = l.Amt,
        FromOnHandQty = l.FromOnHandQty,
        LotManaged = l.LotNo != System,
        LocationManaged = l.FromLocationCode != System || l.ToLocationCode != System,
    };

    /// <summary>One (Location, Lot) part of the FIFO suggestion as a line, or the short qty with no Location or Lot (MM-BR-716).</summary>
    public StockTransferLine Part(StockSuggestionDto? part, decimal qty) => new()
    {
        ItemId = ItemId,
        ItemCd = ItemCd,
        ItemName = ItemName,
        Unit = Unit,
        Qty = qty,
        LotId = part is null || part.LotNo == System ? null : part.LotId,
        LotNo = part?.LotNo,
        FromLocationId = part?.LocationId,
        FromLocationCode = part?.LocationCode,
        ToLocationId = ToLocationId,
        ToLocationCode = ToLocationCode,
        FromOnHandQty = FromOnHandQty,
        LotManaged = LotManaged,
        LocationManaged = LocationManaged,
        Suggested = part is not null,
    };

    /// <summary>
    /// The line of the save. Lot '*' or none is sent as no Lot, and Location '*' or none as no Location, which the API reads as '*'
    /// (MM-BR-363, MM-BR-713). The receiving side takes the Lot the issue used (MM-BR-357).
    /// </summary>
    public SaveStockTransferLineRequest ToRequest()
    {
        var lotNo = string.IsNullOrWhiteSpace(LotNo) || LotNo.Trim() == System ? null : LotNo.Trim().ToUpperInvariant();
        return new(
            ItemId,
            Qty,
            lotNo is null ? null : LotId,
            lotNo,
            IsStar(FromLocationCode) ? null : FromLocationId,
            IsStar(ToLocationCode) ? null : ToLocationId,
            PalletId);
    }

    private static bool IsStar(string? code) => string.IsNullOrWhiteSpace(code) || code.Trim() == System;

    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Transfer types (MM-BR-715) and their chips. The screen makes TR transfers; LT transfers come from the PDA move.</summary>
public static class StockTransferStatus
{
    public const string WarehouseTransfer = "TR";
    public const string LocationTransfer = "LT";

    /// <summary>A saved transfer is a posted stock movement: ok. It has no other status.</summary>
    public static ChipKind ChipOf(string? movType) => movType is null ? ChipKind.Neutral : ChipKind.Ok;
}
