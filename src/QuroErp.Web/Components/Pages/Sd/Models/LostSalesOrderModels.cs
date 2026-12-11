using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>An item class row of the lost sales order grid (sd.report-lost-sales-order.list, SD-BR-962).</summary>
public sealed class LostSalesOrderRow
{
    /// <summary>The grid key: the item class, empty for items without one.</summary>
    public string Key { get; set; } = "";

    public string? ItemClass { get; set; }
    public decimal SoQty { get; set; }
    public decimal SoAmt { get; set; }
    public decimal SalesQty { get; set; }
    public decimal SalesAmt { get; set; }
    public decimal LostQty { get; set; }
    public decimal LostAmt { get; set; }

    public static LostSalesOrderRow From(LostSalesOrderRowDto row) => new()
    {
        Key = row.ItemClass ?? "",
        ItemClass = row.ItemClass,
        SoQty = row.SoQty,
        SoAmt = row.SoAmt,
        SalesQty = row.SalesQty,
        SalesAmt = row.SalesAmt,
        LostQty = row.LostQty,
        LostAmt = row.LostAmt,
    };
}

/// <summary>A lost order line row of the lost sales order detail grid (sd.report-lost-sales-order-detail.list, SD-BR-963).</summary>
public sealed class LostSalesOrderDetailRow
{
    /// <summary>The grid key: the order line id.</summary>
    public string Key { get; set; } = "";

    public string? ItemClass { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public string SoNo { get; set; } = "";
    public string CName { get; set; } = "";
    public DateOnly? SoDt { get; set; }
    public DateOnly? DueDt { get; set; }
    public decimal OnhandQty { get; set; }
    public decimal SoQty { get; set; }
    public decimal ShippedQty { get; set; }
    public decimal LostQty { get; set; }
    public decimal SoPrc { get; set; }
    public string CurrencyCode { get; set; } = "";
    public decimal LostAmt { get; set; }

    public static LostSalesOrderDetailRow From(LostSalesOrderDetailRowDto row) => new()
    {
        Key = row.SalesOrderLineId.ToString(CultureInfo.InvariantCulture),
        ItemClass = row.ItemClass,
        ItemCd = row.ItemCd,
        ItemName = row.ItemName,
        SoNo = row.SoNo,
        CName = row.CName,
        SoDt = row.SoDt,
        DueDt = row.DueDt,
        OnhandQty = row.OnhandQty,
        SoQty = row.SoQty,
        ShippedQty = row.ShippedQty,
        LostQty = row.LostQty,
        SoPrc = row.SoPrc,
        CurrencyCode = row.CurrencyCode,
        LostAmt = row.LostAmt,
    };
}

/// <summary>
/// The number formats of the lost sales order grids: quantities with the SD qty decimals, the price with the SD unit price decimals
/// of the base currency's country, amounts with the base currency's decimals (BC-BR-421 to BC-BR-423).
/// </summary>
public static class LostSalesOrderGrid
{
    public static IReadOnlyList<string> QtyColumns { get; } = ["soQty", "salesQty", "lostQty", "onhandQty", "shippedQty"];

    public static IReadOnlyList<string> AmountColumns { get; } = ["soAmt", "salesAmt", "lostAmt"];

    public const string PriceColumn = "soPrc";

    public static GridDef Adjust(GridDef grid, SalesOrderDecimals decimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c =>
                QtyColumns.Contains(c.Id) ? c with { Fmt = N(decimals.Qty) }
                : AmountColumns.Contains(c.Id) ? c with { Fmt = N(decimals.BaseAmount) }
                : c.Id == PriceColumn ? c with { Fmt = N(decimals.Price) }
                : c),
        ],
    };

    private static string N(int decimals) => "N" + decimals.ToString(CultureInfo.InvariantCulture);
}
