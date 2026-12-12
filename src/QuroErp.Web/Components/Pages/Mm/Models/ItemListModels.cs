using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A row of the item stock list grid (mm.report-item-list.list): one item (MM-BR-652, MM-BR-654).</summary>
public sealed class ItemListRow
{
    /// <summary>The grid key: the item id.</summary>
    public string Key { get; set; } = "";

    public long ItemId { get; set; }
    public bool Unused { get; set; }
    public string? ItemClass { get; set; }
    public string ItemCd { get; set; } = "";
    public string? ItemName { get; set; }
    public decimal OnhandQty { get; set; }
    public decimal? ReorderPoint { get; set; }
    public decimal? SoUsdPrc { get; set; }
    public decimal? UsdPrc { get; set; }
    public decimal SalesQty { get; set; }
    public string? Location { get; set; }
    public string? UpcCode { get; set; }
    public bool HasImage { get; set; }

    public static ItemListRow From(ItemListRowDto row) => new()
    {
        Key = row.ItemId.ToString(CultureInfo.InvariantCulture),
        ItemId = row.ItemId,
        Unused = row.Unused,
        ItemClass = row.ItemClass,
        ItemCd = row.ItemCd,
        ItemName = row.ItemName,
        OnhandQty = row.OnhandQty,
        ReorderPoint = row.ReorderPoint,
        SoUsdPrc = row.SoUsdPrc,
        UsdPrc = row.UsdPrc,
        SalesQty = row.SalesQty,
        Location = row.Location,
        UpcCode = row.UpcCode,
        HasImage = row.HasImage,
    };
}

/// <summary>
/// The item stock list grid: quantities with the MM qty decimals, prices with the MM unit price decimals (BC-BR-421, BC-BR-423).
/// </summary>
public static class ItemListGrid
{
    public static IReadOnlyList<string> QtyColumns { get; } = ["onhandQty", "reorderPoint", "salesQty"];

    public static IReadOnlyList<string> PriceColumns { get; } = ["soUsdPrc", "usdPrc"];

    /// <summary>The stock options in order (MM-BR-651), each shown with Mm.ItemListReport.StockOption.&lt;name&gt;.</summary>
    public static IReadOnlyList<StockViewOption> StockOptions { get; } =
        [StockViewOption.All, StockViewOption.Minus, StockViewOption.Zero, StockViewOption.MinusZero];

    public static GridDef Adjust(GridDef grid, int qtyDecimals, int priceDecimals)
    {
        var qty = "N" + qtyDecimals.ToString(CultureInfo.InvariantCulture);
        var price = "N" + priceDecimals.ToString(CultureInfo.InvariantCulture);
        return grid with
        {
            Columns =
            [
                .. grid.Columns.Select(c =>
                    QtyColumns.Contains(c.Id) ? c with { Fmt = qty }
                    : PriceColumns.Contains(c.Id) ? c with { Fmt = price }
                    : c),
            ],
        };
    }
}
