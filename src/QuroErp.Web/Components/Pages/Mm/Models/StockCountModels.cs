using QuroErp.Contracts.Mm.StockCounts;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// Stock count header on the stock count screen (MM-UC-006). One warehouse per count (MM-BR-703); the item class, item and
/// display option are only the conditions of Create List and are not stored. A saved count changes its remarks only (MM-BR-307).
/// </summary>
public sealed class StockCountHeader
{
    /// <summary>The display option of Create List that lists every item (DISPLAY_OPTIONS 'ALL').</summary>
    public const string AllItems = StockCountRoutes.AllValidFlags;

    public long Id { get; set; }
    public string? CtNo { get; set; }
    public DateOnly? CtDt { get; set; }
    public string? WarehouseCode { get; set; }
    public string? ItemClass { get; set; }
    public string? ItemCd { get; set; }
    public string? ValidFlag { get; set; } = "Y";
    public string? Remarks { get; set; }
    public int LineCount { get; set; }
    public decimal DifAmt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>A saved count keeps its date, warehouse and lines (MM-BR-307).</summary>
    public bool IsSaved => Id != 0;

    public QuroAudit ToAudit() => new(null, null, null, UpdatedAt);

    /// <summary>A row of the find dialog.</summary>
    public static StockCountHeader From(StockCountSummaryDto count) => new()
    {
        Id = count.Id,
        CtNo = count.CtNo,
        CtDt = count.CtDt,
        WarehouseCode = count.WarehouseCode,
        Remarks = count.Remarks,
        LineCount = count.LineCount,
        DifAmt = count.DifAmt,
        UpdatedAt = count.UpdatedAt,
    };

    /// <summary>A new count: every line goes to the API, which reads the book qty and posts the differences (MM-BR-302~304).</summary>
    public SaveStockCountRequest ToCreateRequest(long? warehouseId, IEnumerable<StockCountLine> lines) =>
        new(CtDt, warehouseId, Clean(Remarks), [.. lines.Select(l => l.ToRequest())]);

    /// <summary>A saved count sends its remarks only; anything else is refused (MM-BR-307).</summary>
    public SaveStockCountRequest ToRemarksRequest() => new(null, null, Clean(Remarks), null, UpdatedAt);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// A line of the stock count grid (mm.stock-count.entry): one item, Location and Lot of the header warehouse (MM-BR-358). The book
/// qty and amount come from Create List; the count qty is the only input. The API calculates the stored amounts (MM-BR-302, MM-BR-303).
/// </summary>
public sealed class StockCountLine
{
    /// <summary>The system Location and Lot (MM-BR-713, MM-BR-363).</summary>
    public const string System = "*";

    public long Id { get; set; }
    public int? Seq { get; set; }
    public long? ItemId { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public string? Unit { get; set; }
    public long? LocationId { get; set; }
    public string? LocationCode { get; set; } = System;
    public long? LotId { get; set; }
    public string? LotNo { get; set; } = System;

    /// <summary>The item keeps stock by Lot, so the line may name a Lot other than '*' (MM-BR-363).</summary>
    public bool LotManaged { get; set; }

    /// <summary>The item may keep stock on Locations other than '*' (MM-BR-713).</summary>
    public bool LocationManaged { get; set; }

    /// <summary>The line came from Create List, so its item, Location and Lot stay as listed.</summary>
    public bool Listed { get; set; }

    public decimal? OldQty { get; set; }
    public decimal? OldAmt { get; set; }
    public decimal? NewQty { get; set; }
    public decimal? NewAmt { get; set; }
    public decimal? DifQty { get; set; }
    public decimal? DifAmt { get; set; }

    public bool IsSaved() => Id != 0;

    /// <summary>A line of the count list; the count qty starts at the book qty (MM-BR-301).</summary>
    public static StockCountLine From(StockCountSheetLineDto line) => new()
    {
        ItemId = line.ItemId,
        ItemCd = line.ItemCd,
        ItemName = line.ItemName,
        Unit = line.Unit,
        LocationId = line.LocationId,
        LocationCode = line.LocationCode,
        LotId = line.LotId,
        LotNo = line.LotNo,
        Listed = true,
        OldQty = line.OldQty,
        OldAmt = line.OldAmt,
        NewQty = line.OldQty,
        DifQty = 0m,
    };

    public static StockCountLine From(StockCountLineDto line) => new()
    {
        Id = line.Id,
        Seq = line.Seq,
        ItemId = line.ItemId,
        ItemCd = line.ItemCd,
        ItemName = line.ItemName,
        Unit = line.Unit,
        LocationId = line.LocationId,
        LocationCode = line.LocationCode,
        LotId = line.LotId,
        LotNo = line.LotNo,
        Listed = true,
        OldQty = line.OldQty,
        OldAmt = line.OldAmt,
        NewQty = line.NewQty,
        NewAmt = line.NewAmt,
        DifQty = line.DifQty,
        DifAmt = line.DifAmt,
    };

    /// <summary>
    /// The line's item, count qty, Location and Lot. A listed line names its Lot by id; a line added by hand names it by number, and
    /// an empty Lot is '*' (MM-BR-363).
    /// </summary>
    public SaveStockCountLineRequest ToRequest() =>
        new(ItemId, NewQty, LocationId, LotId, LotId is null && !string.IsNullOrWhiteSpace(LotNo) && LotNo.Trim() != System ? LotNo.Trim() : null);
}

/// <summary>Number formats of the count line columns: MM qty decimals and base currency amount decimals (BC-BR-421~423).</summary>
public static class StockCountFormats
{
    public static IReadOnlyDictionary<string, string> Of(int qtyDecimals, int amountDecimals) => new Dictionary<string, string>
    {
        ["oldQty"] = N(qtyDecimals),
        ["newQty"] = N(qtyDecimals),
        ["difQty"] = N(qtyDecimals),
        ["oldAmt"] = N(amountDecimals),
        ["newAmt"] = N(amountDecimals),
        ["difAmt"] = N(amountDecimals),
    };

    private static string N(int decimals) => "N" + decimals.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
