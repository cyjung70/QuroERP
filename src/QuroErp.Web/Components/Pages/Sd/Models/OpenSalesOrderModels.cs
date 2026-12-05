using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>A customer row of the open sales order grid (sd.report-open-sales-order.list, SD-BR-960).</summary>
public sealed class OpenSalesOrderRow
{
    /// <summary>The grid key: the customer id.</summary>
    public string Key { get; set; } = "";

    public long CustomerId { get; set; }
    public string CName { get; set; } = "";
    public decimal SoAmt { get; set; }
    public decimal ShippedAmt { get; set; }
    public decimal RemainAmt { get; set; }

    public static OpenSalesOrderRow From(OpenSalesOrderRowDto row) => new()
    {
        Key = row.CustomerId.ToString(CultureInfo.InvariantCulture),
        CustomerId = row.CustomerId,
        CName = row.CName,
        SoAmt = row.SoAmt,
        ShippedAmt = row.ShippedAmt,
        RemainAmt = row.RemainAmt,
    };
}

/// <summary>An order line row of the open sales order detail grid (sd.report-open-sales-order-detail.list, SD-BR-961).</summary>
public sealed class OpenSalesOrderDetailRow
{
    /// <summary>The grid key: the order line id.</summary>
    public string Key { get; set; } = "";

    public string CName { get; set; } = "";
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public string SoNo { get; set; } = "";
    public DateOnly? SoDt { get; set; }
    public DateOnly? DueDt { get; set; }
    public decimal SoQty { get; set; }
    public decimal ShippedQty { get; set; }
    public decimal RemainQty { get; set; }
    public decimal SoPrc { get; set; }
    public string CurrencyCode { get; set; } = "";
    public decimal RemainAmt { get; set; }

    public static OpenSalesOrderDetailRow From(OpenSalesOrderDetailRowDto row) => new()
    {
        Key = row.SalesOrderLineId.ToString(CultureInfo.InvariantCulture),
        CName = row.CName,
        ItemCd = row.ItemCd,
        ItemName = row.ItemName,
        SoNo = row.SoNo,
        SoDt = row.SoDt,
        DueDt = row.DueDt,
        SoQty = row.SoQty,
        ShippedQty = row.ShippedQty,
        RemainQty = row.RemainQty,
        SoPrc = row.SoPrc,
        CurrencyCode = row.CurrencyCode,
        RemainAmt = row.RemainAmt,
    };
}

/// <summary>
/// The number formats of the open sales order grids: quantities with the SD qty decimals, the price with the SD unit price decimals
/// of the base currency's country, amounts with the base currency's decimals (BC-BR-421 to BC-BR-423).
/// </summary>
public static class OpenSalesOrderGrid
{
    public static IReadOnlyList<string> QtyColumns { get; } = ["soQty", "shippedQty", "remainQty"];

    public static IReadOnlyList<string> AmountColumns { get; } = ["soAmt", "shippedAmt", "remainAmt"];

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
