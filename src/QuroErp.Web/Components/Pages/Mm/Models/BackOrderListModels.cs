using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A row of the back order grid (mm.back-order-list.list, MM-BR-151): an order waiting for a received item.</summary>
public sealed class BackOrderListRow
{
    /// <summary>The grid key: the item and the order.</summary>
    public string Key { get; set; } = "";

    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public decimal GrQty { get; set; }
    public string CName { get; set; } = "";
    public string SoNo { get; set; } = "";
    public DateOnly? SoDt { get; set; }
    public decimal BoQty { get; set; }

    /// <summary>The address that opens the order (MM-BR-152), as the API gives it.</summary>
    public string SalesOrderPath { get; set; } = "";

    public static BackOrderListRow From(BackOrderRowDto row) => new()
    {
        Key = string.Create(CultureInfo.InvariantCulture, $"{row.ItemId}-{row.SalesOrderId}"),
        ItemCd = row.ItemCd,
        ItemName = row.ItemName,
        GrQty = row.GrQty,
        CName = row.CName,
        SoNo = row.SoNo,
        SoDt = row.SoDt,
        BoQty = row.BoQty,
        SalesOrderPath = row.SalesOrderPath,
    };
}

/// <summary>The back order grid: grouped by item (MM-BR-151), quantities with the decimals of the localization settings.</summary>
public static class BackOrderListGrid
{
    public static readonly IReadOnlyList<string> GroupBy = ["itemCd"];

    /// <summary>The order number opens its order on the sales order screen (MM-BR-152).</summary>
    public static readonly IReadOnlyList<GridLink> Links = [new("soNo", "/sd/sales-order/{soNo}")];

    public static GridDef Adjust(GridDef grid, int qtyDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => c.Id is "grQty" or "boQty"
                ? c with { Fmt = "N" + qtyDecimals.ToString(CultureInfo.InvariantCulture) }
                : c),
        ],
    };
}
