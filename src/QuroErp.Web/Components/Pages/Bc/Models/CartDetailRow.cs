using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Bc.Carts;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>A row of the cart contents grid (bc.cart-detail.list, SD-BR-605): a line of my cart by its line number.</summary>
public sealed class CartDetailRow
{
    /// <summary>The row key of the grid: the line number.</summary>
    public int Key => RowNo;

    public int RowNo { get; set; }
    public int CartNo { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public decimal Qty { get; set; }

    public static CartDetailRow From(CartItemDto line) => new()
    {
        RowNo = line.RowNo,
        CartNo = line.CartNo,
        ItemCd = line.ItemCd,
        ItemName = line.ItemName,
        Qty = line.Qty,
    };
}

/// <summary>The cart contents grid: the quantity with the decimals of the localization settings.</summary>
public static class CartDetailGrid
{
    public static GridDef Adjust(GridDef grid, int qtyDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => c.Id == "qty" ? c with { Fmt = "N" + qtyDecimals.ToString(CultureInfo.InvariantCulture) } : c),
        ],
    };
}
