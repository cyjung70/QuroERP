using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.MonthlyAverageSales;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The columns of the monthly average sales report, shared by the PDF and the sheet so both show the same values.</summary>
public static class MonthlyAverageSalesText
{
    /// <summary>The value columns in order (SD-BR-967): this year, the monthly average, then 2W, 1M, 2M, 3M and 1Y; qty then amount.</summary>
    public static IReadOnlyList<string> ValueKeys { get; } =
    [
        "Print.MonthlyAverageSales.ThisYearQty", "Print.MonthlyAverageSales.ThisYearAmt",
        "Print.MonthlyAverageSales.AvgQty", "Print.MonthlyAverageSales.AvgAmt",
        "Print.MonthlyAverageSales.Qty14", "Print.MonthlyAverageSales.Amt14",
        "Print.MonthlyAverageSales.Qty30", "Print.MonthlyAverageSales.Amt30",
        "Print.MonthlyAverageSales.Qty60", "Print.MonthlyAverageSales.Amt60",
        "Print.MonthlyAverageSales.Qty90", "Print.MonthlyAverageSales.Amt90",
        "Print.MonthlyAverageSales.Qty365", "Print.MonthlyAverageSales.Amt365",
    ];

    /// <summary>The text columns: the item class in the summary, the item code and name in the detail (SD-BR-968).</summary>
    public static IReadOnlyList<string> TextKeys(MonthlyAverageSalesPrint print) =>
        print.Detail
            ? ["Print.MonthlyAverageSales.ItemCd", "Print.MonthlyAverageSales.ItemName"]
            : ["Print.MonthlyAverageSales.ItemClass"];

    public static IReadOnlyList<string?> Texts(MonthlyAverageSalesPrint print, MonthlyAverageSalesRowDto r) =>
        print.Detail ? [r.ItemCd, r.ItemName] : [r.ItemClass];

    public static IReadOnlyList<decimal> Values(MonthlyAverageSalesRowDto r) =>
    [
        r.ThisYearQty, r.ThisYearAmt, r.AvgQty, r.AvgAmt, r.Qty14, r.Amt14, r.Qty30, r.Amt30, r.Qty60, r.Amt60, r.Qty90, r.Amt90,
        r.Qty365, r.Amt365,
    ];

    /// <summary>The total row: the sum of each column of the rows.</summary>
    public static IReadOnlyList<decimal> Totals(IReadOnlyList<MonthlyAverageSalesRowDto> rows) =>
        [.. Enumerable.Range(0, ValueKeys.Count).Select(i => rows.Sum(r => Values(r)[i]))];

    /// <summary>Qty columns are the even ones, amount columns the odd ones.</summary>
    public static int DecimalsOf(MonthlyAverageSalesPrint print, int column) => column % 2 == 0 ? print.QtyDecimals : print.AmountDecimals;

    public static string Title(MonthlyAverageSalesPrint print) =>
        print.Detail ? "Print.MonthlyAverageSales.Title.Detail" : "Print.MonthlyAverageSales.Title";
}

/// <summary>Monthly average sales report: the HTML template as PDF, and the same rows as one XLSX sheet (SD-BR-969).</summary>
public sealed class MonthlyAverageSalesDocument(IPdfRenderer pdf, IExcelWriter excel) : IMonthlyAverageSalesDocument
{
    public Task<byte[]> PdfAsync(MonthlyAverageSalesPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);

    public byte[] Excel(MonthlyAverageSalesPrint print, CultureInfo culture)
    {
        string T(string key) => PrintText.Get(key, culture);
        var fields = print.Conditions.Select(c => new ExcelField(T(c.LabelKey), c.Value)).ToList();
        List<ExcelColumn> columns =
        [
            .. MonthlyAverageSalesText.TextKeys(print).Select(k => new ExcelColumn(T(k))),
            .. MonthlyAverageSalesText.ValueKeys.Select((k, i) => new ExcelColumn(T(k), MonthlyAverageSalesText.DecimalsOf(print, i))),
        ];
        var rows = print.Rows
            .Select(r => (IReadOnlyList<object?>)
                [.. MonthlyAverageSalesText.Texts(print, r).Cast<object?>(), .. MonthlyAverageSalesText.Values(r).Cast<object?>()])
            .ToList();
        if (print.Rows.Count > 0)
        {
            var blanks = MonthlyAverageSalesText.TextKeys(print).Count - 1;
            rows.Add(
            [
                T("Print.MonthlyAverageSales.Total"), .. Enumerable.Repeat<object?>(null, blanks),
                .. MonthlyAverageSalesText.Totals(print.Rows).Cast<object?>(),
            ]);
        }
        return excel.Write(new ExcelSheet(T(MonthlyAverageSalesText.Title(print)), fields, columns, rows));
    }
}
