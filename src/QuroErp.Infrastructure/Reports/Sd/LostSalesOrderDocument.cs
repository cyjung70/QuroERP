using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.LostSalesOrder;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The columns of the lost sales order report, shared by the PDF and the sheet so both show the same values.</summary>
public static class LostSalesOrderText
{
    /// <summary>The summary's number columns after the item class, in order, and whether each is an amount (SD-BR-962).</summary>
    public static IReadOnlyList<(string Key, bool Amount)> SummaryKeys { get; } =
    [
        ("Print.LostSalesOrder.SoQty", false), ("Print.LostSalesOrder.SoAmt", true),
        ("Print.LostSalesOrder.SalesQty", false), ("Print.LostSalesOrder.SalesAmt", true),
        ("Print.LostSalesOrder.LostQty", false), ("Print.LostSalesOrder.LostAmt", true),
    ];

    /// <summary>The detail's text columns, in order (SD-BR-963).</summary>
    public static IReadOnlyList<string> DetailTextKeys { get; } =
    [
        "Print.LostSalesOrder.ItemClass", "Print.LostSalesOrder.ItemCd", "Print.LostSalesOrder.ItemName", "Print.LostSalesOrder.SoNo",
        "Print.LostSalesOrder.CName", "Print.LostSalesOrder.SoDt", "Print.LostSalesOrder.DueDt",
    ];

    /// <summary>The detail's qty columns, in order (SD-BR-963).</summary>
    public static IReadOnlyList<string> DetailQtyKeys { get; } =
        ["Print.LostSalesOrder.OnhandQty", "Print.LostSalesOrder.SoQty", "Print.LostSalesOrder.ShippedQty", "Print.LostSalesOrder.LostQty"];

    public static IReadOnlyList<decimal> Values(LostSalesOrderRowDto r) => [r.SoQty, r.SoAmt, r.SalesQty, r.SalesAmt, r.LostQty, r.LostAmt];

    public static IReadOnlyList<decimal> Totals(IReadOnlyList<LostSalesOrderRowDto> rows) =>
    [
        rows.Sum(r => r.SoQty), rows.Sum(r => r.SoAmt), rows.Sum(r => r.SalesQty), rows.Sum(r => r.SalesAmt), rows.Sum(r => r.LostQty),
        rows.Sum(r => r.LostAmt),
    ];

    public static IReadOnlyList<string?> Texts(LostSalesOrderDetailRowDto r, CultureInfo culture) =>
        [r.ItemClass, r.ItemCd, r.ItemName, r.SoNo, r.CName, r.SoDt.ToString("d", culture), r.DueDt?.ToString("d", culture)];

    public static IReadOnlyList<decimal> Qtys(LostSalesOrderDetailRowDto r) => [r.OnhandQty, r.SoQty, r.ShippedQty, r.LostQty];

    public static string Title(LostSalesOrderPrint print) =>
        print.Detail ? "Print.LostSalesOrder.Title.Detail" : "Print.LostSalesOrder.Title";
}

/// <summary>Lost sales order report: the HTML template as PDF, and the same rows as one XLSX sheet (SD-BR-969).</summary>
public sealed class LostSalesOrderDocument(IPdfRenderer pdf, IExcelWriter excel) : ILostSalesOrderDocument
{
    public Task<byte[]> PdfAsync(LostSalesOrderPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);

    public byte[] Excel(LostSalesOrderPrint print, CultureInfo culture)
    {
        string T(string key) => PrintText.Get(key, culture);
        var fields = print.Conditions.Select(c => new ExcelField(T(c.LabelKey), c.Value)).ToList();
        return excel.Write(print.DetailRows is { } detail
            ? new ExcelSheet(T(LostSalesOrderText.Title(print)), fields, DetailColumns(print, T), DetailRows(print, detail, culture, T))
            : new ExcelSheet(T(LostSalesOrderText.Title(print)), fields, SummaryColumns(print, T), SummaryRows(print.Rows ?? [], T)));
    }

    private static List<ExcelColumn> SummaryColumns(LostSalesOrderPrint print, Func<string, string> t) =>
    [
        new(t("Print.LostSalesOrder.ItemClass")),
        .. LostSalesOrderText.SummaryKeys.Select(k => new ExcelColumn(t(k.Key), k.Amount ? print.AmountDecimals : print.QtyDecimals)),
    ];

    private static List<IReadOnlyList<object?>> SummaryRows(IReadOnlyList<LostSalesOrderRowDto> rows, Func<string, string> t)
    {
        var list = rows.Select(r => (IReadOnlyList<object?>)[r.ItemClass, .. LostSalesOrderText.Values(r).Cast<object?>()]).ToList();
        if (rows.Count > 0)
        {
            list.Add([t("Print.LostSalesOrder.Total"), .. LostSalesOrderText.Totals(rows).Cast<object?>()]);
        }
        return list;
    }

    // The price column has no fixed decimals: each order keeps its own currency's, so the sheet takes the value as it is
    private static List<ExcelColumn> DetailColumns(LostSalesOrderPrint print, Func<string, string> t) =>
    [
        .. LostSalesOrderText.DetailTextKeys.Select(k => new ExcelColumn(t(k))),
        .. LostSalesOrderText.DetailQtyKeys.Select(k => new ExcelColumn(t(k), print.QtyDecimals)),
        new(t("Print.LostSalesOrder.SoPrc")),
        new(t("Print.LostSalesOrder.CurrencyCode")),
        new(t("Print.LostSalesOrder.LostAmt"), print.AmountDecimals),
    ];

    // The total row sums the lost qty and amount; the other qty columns repeat per item and do not add up
    private static List<IReadOnlyList<object?>> DetailRows(
        LostSalesOrderPrint print, IReadOnlyList<LostSalesOrderDetailRowDto> rows, CultureInfo culture, Func<string, string> t)
    {
        var list = rows.Select(r => (IReadOnlyList<object?>)
        [
            .. LostSalesOrderText.Texts(r, culture).Cast<object?>(), .. LostSalesOrderText.Qtys(r).Cast<object?>(),
            decimal.Round(r.SoPrc, print.PriceDecimalsOf(r.CurrencyCode)), r.CurrencyCode, r.LostAmt,
        ]).ToList();
        if (rows.Count > 0)
        {
            list.Add(
            [
                t("Print.LostSalesOrder.Total"), null, null, null, null, null, null, null, null, null, rows.Sum(r => r.LostQty), null, null,
                rows.Sum(r => r.LostAmt),
            ]);
        }
        return list;
    }
}
