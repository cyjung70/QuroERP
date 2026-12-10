using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// A row of the monthly average sales grid (sd.report-monthly-average-sales.list): an item class, or an item in the detail
/// (SD-BR-967, SD-BR-968).
/// </summary>
public sealed class MonthlyAverageSalesRow
{
    /// <summary>The grid key: the item id in the detail, the item class in the summary.</summary>
    public string Key { get; set; } = "";

    public string? ItemClass { get; set; }
    public long? ItemId { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public decimal ThisYearQty { get; set; }
    public decimal ThisYearAmt { get; set; }
    public decimal AvgQty { get; set; }
    public decimal AvgAmt { get; set; }
    public decimal Qty14 { get; set; }
    public decimal Amt14 { get; set; }
    public decimal Qty30 { get; set; }
    public decimal Amt30 { get; set; }
    public decimal Qty60 { get; set; }
    public decimal Amt60 { get; set; }
    public decimal Qty90 { get; set; }
    public decimal Amt90 { get; set; }
    public decimal Qty365 { get; set; }
    public decimal Amt365 { get; set; }

    public static MonthlyAverageSalesRow From(MonthlyAverageSalesRowDto row) => new()
    {
        Key = row.ItemId?.ToString(CultureInfo.InvariantCulture) ?? row.ItemClass ?? "",
        ItemClass = row.ItemClass,
        ItemId = row.ItemId,
        ItemCd = row.ItemCd,
        ItemName = row.ItemName,
        ThisYearQty = row.ThisYearQty,
        ThisYearAmt = row.ThisYearAmt,
        AvgQty = row.AvgQty,
        AvgAmt = row.AvgAmt,
        Qty14 = row.Qty14,
        Amt14 = row.Amt14,
        Qty30 = row.Qty30,
        Amt30 = row.Amt30,
        Qty60 = row.Qty60,
        Amt60 = row.Amt60,
        Qty90 = row.Qty90,
        Amt90 = row.Amt90,
        Qty365 = row.Qty365,
        Amt365 = row.Amt365,
    };
}

/// <summary>
/// The monthly average sales grid for the view: quantities with the SD qty decimals, amounts with the base currency's decimals
/// (BC-BR-421, BC-BR-423), the item class only in the summary and the item code and name only in the detail (SD-BR-968).
/// </summary>
public static class MonthlyAverageSalesGrid
{
    public static IReadOnlyList<string> QtyColumns { get; } = ["thisYearQty", "avgQty", "qty14", "qty30", "qty60", "qty90", "qty365"];

    public static IReadOnlyList<string> AmountColumns { get; } = ["thisYearAmt", "avgAmt", "amt14", "amt30", "amt60", "amt90", "amt365"];

    public static IReadOnlyList<string> DetailColumns { get; } = ["itemCd", "itemName"];

    public const string ClassColumn = "itemClass";

    public static GridDef Adjust(GridDef grid, bool detail, int qtyDecimals, int amountDecimals)
    {
        var qty = "N" + qtyDecimals.ToString(CultureInfo.InvariantCulture);
        var amount = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture);
        return grid with
        {
            Columns =
            [
                .. grid.Columns.Select(c =>
                    QtyColumns.Contains(c.Id) ? c with { Fmt = qty }
                    : AmountColumns.Contains(c.Id) ? c with { Fmt = amount }
                    : DetailColumns.Contains(c.Id) ? c with { Hidden = !detail }
                    : c.Id == ClassColumn ? c with { Hidden = detail }
                    : c),
            ],
        };
    }
}
