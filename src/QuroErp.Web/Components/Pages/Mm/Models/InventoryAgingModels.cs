using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A row of the inventory aging grid (mm.report-inventory-aging.list): an item class, or an item in the detail.</summary>
public sealed class InventoryAgingRow
{
    /// <summary>The grid key: the item id in the detail, the item class in the summary.</summary>
    public string Key { get; set; } = "";

    public string? ItemClass { get; set; }
    public long? ItemId { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public decimal Term1Qty { get; set; }
    public decimal Term2Qty { get; set; }
    public decimal Term3Qty { get; set; }
    public decimal Term4Qty { get; set; }
    public decimal Term5Qty { get; set; }
    public decimal Term6Qty { get; set; }

    public static InventoryAgingRow From(InventoryAgingRowDto row) => new()
    {
        Key = row.ItemId?.ToString(CultureInfo.InvariantCulture) ?? row.ItemClass ?? "",
        ItemClass = row.ItemClass,
        ItemId = row.ItemId,
        ItemCd = row.ItemCd,
        ItemName = row.ItemName,
        Term1Qty = row.Term1Qty,
        Term2Qty = row.Term2Qty,
        Term3Qty = row.Term3Qty,
        Term4Qty = row.Term4Qty,
        Term5Qty = row.Term5Qty,
        Term6Qty = row.Term6Qty,
    };
}

/// <summary>
/// The inventory aging grid for the view: the term columns titled for the term days N (MM-BR-655), quantities with the MM qty
/// decimals (BC-BR-421), and the item code and name only in the detail (MM-BR-656).
/// </summary>
public static class InventoryAgingGrid
{
    public static IReadOnlyList<string> TermColumns { get; } = ["term1Qty", "term2Qty", "term3Qty", "term4Qty", "term5Qty", "term6Qty"];

    public static IReadOnlyList<string> DetailColumns { get; } = ["itemCd", "itemName"];

    public static GridDef Adjust(GridDef grid, bool detail, int terms, int qtyDecimals)
    {
        var qty = "N" + qtyDecimals.ToString(CultureInfo.InvariantCulture);
        var titles = InventoryAgingTerms.Titles(terms);
        return grid with
        {
            Columns =
            [
                .. grid.Columns.Select(c =>
                {
                    var term = IndexOf(TermColumns, c.Id);
                    return term >= 0 ? c with { Fmt = qty, Label = titles[term] }
                        : DetailColumns.Contains(c.Id) ? c with { Hidden = !detail }
                        : c;
                }),
            ],
        };
    }

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == value)
            {
                return i;
            }
        }
        return -1;
    }
}
