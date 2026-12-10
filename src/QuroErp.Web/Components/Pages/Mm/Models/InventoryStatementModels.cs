using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A row of the inventory statement grid (mm.report-inventory-statement.list): an item class, or an item in the detail.</summary>
public sealed class InventoryStatementRow
{
    /// <summary>The grid key: the item id in the detail, the item class in the summary.</summary>
    public string Key { get; set; } = "";

    public string? ItemClass { get; set; }
    public long? ItemId { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public decimal CarryOverQty { get; set; }
    public decimal PurchaseQty { get; set; }
    public decimal SalesQty { get; set; }
    public decimal DiffQty { get; set; }
    public decimal OnhandQty { get; set; }
    public decimal FobAmt { get; set; }
    public decimal StockAmt { get; set; }
    public decimal SalesAmt { get; set; }

    public static InventoryStatementRow From(InventoryStatementRowDto row) => new()
    {
        Key = row.ItemId?.ToString(CultureInfo.InvariantCulture) ?? row.ItemClass ?? "",
        ItemClass = row.ItemClass,
        ItemId = row.ItemId,
        ItemCd = row.ItemCd,
        ItemName = row.ItemName,
        CarryOverQty = row.CarryOverQty,
        PurchaseQty = row.PurchaseQty,
        SalesQty = row.SalesQty,
        DiffQty = row.DiffQty,
        OnhandQty = row.OnhandQty,
        FobAmt = row.FobAmt,
        StockAmt = row.StockAmt,
        SalesAmt = row.SalesAmt,
    };
}

/// <summary>
/// The inventory statement grid for the view: quantities with the MM qty decimals, amounts with the base currency's decimals
/// (BC-BR-421, BC-BR-423), and the item code and name only in the detail (MM-BR-658).
/// </summary>
public static class InventoryStatementGrid
{
    public static IReadOnlyList<string> QtyColumns { get; } = ["carryOverQty", "purchaseQty", "salesQty", "diffQty", "onhandQty"];

    public static IReadOnlyList<string> AmountColumns { get; } = ["fobAmt", "stockAmt", "salesAmt"];

    public static IReadOnlyList<string> DetailColumns { get; } = ["itemCd", "itemName"];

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
                    : c),
            ],
        };
    }
}
