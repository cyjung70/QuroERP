using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A row of the stock reconciliation grid (mm.stock-reconciliation.list): an item + warehouse or an item total.</summary>
public sealed class StockReconciliationRow
{
    /// <summary>The grid key: item id and warehouse id, or the item id with "ITEM" for the item total.</summary>
    public string Key { get; set; } = "";

    public string Kind { get; set; } = "";
    public string KindText { get; set; } = "";
    public long ItemId { get; set; }
    public string ItemCd { get; set; } = "";
    public string? ItemName { get; set; }
    public long? WarehouseId { get; set; }
    public string? WarehouseCode { get; set; }
    public decimal OnhandQty { get; set; }
    public decimal LedgerQty { get; set; }
    public decimal DiffQty { get; set; }

    /// <param name="kindText">The display text of the row's kind, in the user's language.</param>
    public static StockReconciliationRow From(StockReconciliationRowDto row, string kindText) => new()
    {
        Key = string.Create(
            CultureInfo.InvariantCulture, $"{row.ItemId}-{(row.WarehouseId is { } w ? w.ToString(CultureInfo.InvariantCulture) : row.Kind)}"),
        Kind = row.Kind,
        KindText = kindText,
        ItemId = row.ItemId,
        ItemCd = row.ItemCd,
        ItemName = row.ItemName,
        WarehouseId = row.WarehouseId,
        WarehouseCode = row.WarehouseCode,
        OnhandQty = row.OnhandQty,
        LedgerQty = row.LedgerQty,
        DiffQty = row.DiffQty,
    };
}

/// <summary>The stock reconciliation grid with the MM qty decimals (BC-BR-423).</summary>
public static class StockReconciliationGrid
{
    public static IReadOnlyList<string> QtyColumns { get; } = ["onhandQty", "ledgerQty", "diffQty"];

    public static GridDef Adjust(GridDef grid, int qtyDecimals)
    {
        var qty = "N" + qtyDecimals.ToString(CultureInfo.InvariantCulture);
        return grid with { Columns = [.. grid.Columns.Select(c => QtyColumns.Contains(c.Id) ? c with { Fmt = qty } : c)] };
    }
}
