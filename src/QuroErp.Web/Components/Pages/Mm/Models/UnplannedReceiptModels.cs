using System.Globalization;
using QuroErp.Contracts.Mm.UnplannedReceipts;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// Unplanned receipt header on the unplanned receipt screen (MM-UC-005). The header warehouse is the default warehouse of a new line
/// (MM-BR-703). A receipt with saved lines keeps its date (MM-BR-205); the department, requestor and remarks can change.
/// </summary>
public sealed class UnplannedReceiptHeader
{
    public long Id { get; set; }
    public string? UrNo { get; set; }
    public DateOnly? UrDt { get; set; }
    public string? Dept { get; set; }
    public string? Requestor { get; set; }
    public string? Remarks { get; set; }
    public string? WarehouseCode { get; set; }
    public int LineCount { get; set; }
    public decimal TotAmt { get; set; }

    /// <summary>The stored receipt has lines, so its date stays (MM-BR-205).</summary>
    public bool HasSavedLines { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    public bool IsSaved => Id != 0;

    public QuroAudit ToAudit() => new(CreatedBy, CreatedAt, UpdatedBy, UpdatedAt);

    /// <summary>A row of the find dialog.</summary>
    public static UnplannedReceiptHeader From(UnplannedReceiptSummaryDto receipt) => new()
    {
        Id = receipt.Id,
        UrNo = receipt.UrNo,
        UrDt = receipt.UrDt,
        Dept = receipt.Dept,
        Requestor = receipt.Requestor,
        Remarks = receipt.Remarks,
        WarehouseCode = receipt.WarehouseCode,
        LineCount = receipt.LineCount,
        TotAmt = receipt.TotAmt,
        UpdatedAt = receipt.UpdatedAt,
    };

    public static UnplannedReceiptHeader From(UnplannedReceiptDto receipt) => new()
    {
        Id = receipt.Id,
        UrNo = receipt.UrNo,
        UrDt = receipt.UrDt,
        Dept = receipt.Dept,
        Requestor = receipt.Requestor,
        Remarks = receipt.Remarks,
        WarehouseCode = receipt.WarehouseCode,
        LineCount = receipt.Lines.Count,
        TotAmt = receipt.TotAmt,
        HasSavedLines = receipt.Lines.Count > 0,
        UpdatedAt = receipt.UpdatedAt,
        CreatedAt = receipt.CreatedAt,
        CreatedBy = receipt.CreatedBy,
        UpdatedBy = receipt.UpdatedBy,
    };

    /// <summary>
    /// The header and every kept line in screen order: saved lines go back unchanged with their id (MM-BR-206), saved lines left out
    /// are taken back, and lines without an id are received (MM-BR-204).
    /// </summary>
    public SaveUnplannedReceiptRequest ToRequest(bool isNew, long? warehouseId, IEnumerable<UnplannedReceiptLine> lines) =>
        new(UrDt, Clean(Dept), Clean(Requestor)?.ToUpperInvariant(), Clean(Remarks), warehouseId, [.. lines.Select(l => l.ToRequest())],
            isNew ? null : UpdatedAt);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// A line of the unplanned receipt grid (mm.unplanned-receipt.entry): the item, its warehouse (default = the header warehouse,
/// MM-BR-703), Location and Lot ('*' by default, MM-BR-713, MM-BR-363), the qty and the amount (0 = free receipt, MM-BR-203). A
/// saved line does not change; it is deleted and added again (MM-BR-206).
/// </summary>
public sealed class UnplannedReceiptLine
{
    /// <summary>The system Location and Lot (MM-BR-713, MM-BR-363).</summary>
    public const string System = "*";

    public long Id { get; set; }
    public int? Seq { get; set; }
    public long? ItemId { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public string? Unit { get; set; }
    public long? WarehouseId { get; set; }
    public string? WarehouseCode { get; set; }
    public long? LocationId { get; set; }
    public string? LocationCode { get; set; } = System;
    public long? LotId { get; set; }
    public string? LotNo { get; set; } = System;
    public decimal? UrQty { get; set; }
    public decimal? UrAmt { get; set; }
    public decimal? OnHandQty { get; set; }

    /// <summary>The item keeps stock by Lot, so the line may name a Lot other than '*' (MM-BR-363).</summary>
    public bool LotManaged { get; set; }

    /// <summary>The item may keep stock on Locations other than '*' (MM-BR-713).</summary>
    public bool LocationManaged { get; set; }

    /// <summary>A Kit is received as its components on Location and Lot '*' (MM-BR-007).</summary>
    public bool Kit { get; set; }

    public bool IsSaved() => Id != 0;

    public static UnplannedReceiptLine From(UnplannedReceiptLineDto line) => new()
    {
        Id = line.Id,
        Seq = line.Seq,
        ItemId = line.ItemId,
        ItemCd = line.ItemCd,
        ItemName = line.ItemName,
        Unit = line.Unit,
        WarehouseId = line.WarehouseId,
        WarehouseCode = line.WarehouseCode,
        LocationId = line.LocationId,
        LocationCode = line.LocationCode,
        LotId = line.LotId,
        LotNo = line.LotNo,
        UrQty = line.UrQty,
        UrAmt = line.UrAmt,
        OnHandQty = line.OnHandQty,
    };

    /// <summary>A line read from a line file: the item, qty and amount with the header warehouse (MM-BR-211).</summary>
    public static UnplannedReceiptLine From(UnplannedReceiptUploadLineDto line, string? warehouseCode) => new()
    {
        ItemId = line.ItemId,
        ItemCd = line.ItemCd,
        ItemName = line.ItemName,
        Unit = line.Unit,
        WarehouseId = line.WarehouseId,
        WarehouseCode = warehouseCode,
        UrQty = line.UrQty,
        UrAmt = line.UrAmt,
        Kit = line.ItemType == "KIT",
    };

    /// <summary>
    /// A saved line goes back as stored (MM-BR-206). A new line names its Location by id and its Lot by id or typed number; an empty
    /// Location or Lot is '*' (MM-BR-713, MM-BR-363, MM-BR-365).
    /// </summary>
    public SaveUnplannedReceiptLineRequest ToRequest() => IsSaved()
        ? new(Id, ItemId, UrQty, UrAmt, WarehouseId, LocationId, LotId)
        : new(null, ItemId, UrQty, UrAmt, WarehouseId, LocationId, LotId,
            LotId is null && !string.IsNullOrWhiteSpace(LotNo) && LotNo.Trim() != System ? LotNo.Trim().ToUpperInvariant() : null);
}

/// <summary>Number formats of the line columns: MM qty decimals and base currency amount decimals (BC-BR-421~423).</summary>
public static class UnplannedReceiptFormats
{
    public static IReadOnlyDictionary<string, string> Of(int qtyDecimals, int amountDecimals) => new Dictionary<string, string>
    {
        ["urQty"] = N(qtyDecimals),
        ["onHandQty"] = N(qtyDecimals),
        ["urAmt"] = N(amountDecimals),
    };

    private static string N(int decimals) => "N" + decimals.ToString(CultureInfo.InvariantCulture);
}
