using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.OpenSalesOrder;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The columns of the open sales order report, shared by the PDF and the sheet so both show the same values.</summary>
public static class OpenSalesOrderText
{
    /// <summary>The summary's amount columns, in order (SD-BR-960).</summary>
    public static IReadOnlyList<string> AmountKeys { get; } =
        ["Print.OpenSalesOrder.SoAmt", "Print.OpenSalesOrder.ShippedAmt", "Print.OpenSalesOrder.RemainAmt"];

    /// <summary>The detail's text columns, in order (SD-BR-961).</summary>
    public static IReadOnlyList<string> DetailTextKeys { get; } =
    [
        "Print.OpenSalesOrder.CName", "Print.OpenSalesOrder.ItemCd", "Print.OpenSalesOrder.ItemName", "Print.OpenSalesOrder.SoNo",
        "Print.OpenSalesOrder.SoDt", "Print.OpenSalesOrder.DueDt",
    ];

    /// <summary>The detail's qty columns, in order (SD-BR-961).</summary>
    public static IReadOnlyList<string> DetailQtyKeys { get; } =
        ["Print.OpenSalesOrder.SoQty", "Print.OpenSalesOrder.ShippedQty", "Print.OpenSalesOrder.RemainQty"];

    public static IReadOnlyList<decimal> Amounts(OpenSalesOrderRowDto r) => [r.SoAmt, r.ShippedAmt, r.RemainAmt];

    public static IReadOnlyList<decimal> Totals(IReadOnlyList<OpenSalesOrderRowDto> rows) =>
        [rows.Sum(r => r.SoAmt), rows.Sum(r => r.ShippedAmt), rows.Sum(r => r.RemainAmt)];

    public static IReadOnlyList<string?> Texts(OpenSalesOrderDetailRowDto r, CultureInfo culture) =>
        [r.CName, r.ItemCd, r.ItemName, r.SoNo, r.SoDt.ToString("d", culture), r.DueDt?.ToString("d", culture)];

    public static IReadOnlyList<decimal> Qtys(OpenSalesOrderDetailRowDto r) => [r.SoQty, r.ShippedQty, r.RemainQty];

    public static string Title(OpenSalesOrderPrint print) =>
        print.Detail ? "Print.OpenSalesOrder.Title.Detail" : "Print.OpenSalesOrder.Title";
}

/// <summary>Open sales order report: the HTML template as PDF, and the same rows as one XLSX sheet (SD-BR-969).</summary>
public sealed class OpenSalesOrderDocument(IPdfRenderer pdf, IExcelWriter excel) : IOpenSalesOrderDocument
{
    public Task<byte[]> PdfAsync(OpenSalesOrderPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);

    public byte[] Excel(OpenSalesOrderPrint print, CultureInfo culture)
    {
        string T(string key) => PrintText.Get(key, culture);
        var fields = print.Conditions.Select(c => new ExcelField(T(c.LabelKey), c.Value)).ToList();
        return excel.Write(print.DetailRows is { } detail
            ? new ExcelSheet(T(OpenSalesOrderText.Title(print)), fields, DetailColumns(print, T), DetailRows(print, detail, culture, T))
            : new ExcelSheet(T(OpenSalesOrderText.Title(print)), fields, SummaryColumns(print, T), SummaryRows(print.Rows ?? [], T)));
    }

    private static List<ExcelColumn> SummaryColumns(OpenSalesOrderPrint print, Func<string, string> t) =>
        [new(t("Print.OpenSalesOrder.CName")), .. OpenSalesOrderText.AmountKeys.Select(k => new ExcelColumn(t(k), print.AmountDecimals))];

    private static List<IReadOnlyList<object?>> SummaryRows(IReadOnlyList<OpenSalesOrderRowDto> rows, Func<string, string> t)
    {
        var list = rows.Select(r => (IReadOnlyList<object?>)[r.CName, .. OpenSalesOrderText.Amounts(r).Cast<object?>()]).ToList();
        if (rows.Count > 0)
        {
            list.Add([t("Print.OpenSalesOrder.Total"), .. OpenSalesOrderText.Totals(rows).Cast<object?>()]);
        }
        return list;
    }

    // The price column has no fixed decimals: each order keeps its own currency's, so the sheet takes the value as it is
    private static List<ExcelColumn> DetailColumns(OpenSalesOrderPrint print, Func<string, string> t) =>
    [
        .. OpenSalesOrderText.DetailTextKeys.Select(k => new ExcelColumn(t(k))),
        .. OpenSalesOrderText.DetailQtyKeys.Select(k => new ExcelColumn(t(k), print.QtyDecimals)),
        new(t("Print.OpenSalesOrder.SoPrc")),
        new(t("Print.OpenSalesOrder.CurrencyCode")),
        new(t("Print.OpenSalesOrder.RemainAmt"), print.AmountDecimals),
    ];

    private static List<IReadOnlyList<object?>> DetailRows(
        OpenSalesOrderPrint print, IReadOnlyList<OpenSalesOrderDetailRowDto> rows, CultureInfo culture, Func<string, string> t)
    {
        var list = rows.Select(r => (IReadOnlyList<object?>)
        [
            .. OpenSalesOrderText.Texts(r, culture).Cast<object?>(), .. OpenSalesOrderText.Qtys(r).Cast<object?>(),
            decimal.Round(r.SoPrc, print.PriceDecimalsOf(r.CurrencyCode)), r.CurrencyCode, r.RemainAmt,
        ]).ToList();
        if (rows.Count > 0)
        {
            list.Add([t("Print.OpenSalesOrder.Total"), null, null, null, null, null, null, null, null, null, null, rows.Sum(r => r.RemainAmt)]);
        }
        return list;
    }
}
