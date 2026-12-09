using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.PeriodSales;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The columns and labels of the period sales report PDF (SD-BR-965, SD-BR-966).</summary>
public static class PeriodSalesText
{
    /// <summary>The print resource key of a text column.</summary>
    public static string ColumnKey(PeriodSalesColumn column) => "Print.PeriodSales." + column;

    /// <summary>The print resource key of a row basis's name.</summary>
    public static string ViewKey(PeriodSalesView view) => "Print.PeriodSales.View." + view;

    /// <summary>The print resource key of a month, 1 to 12.</summary>
    public static string MonthKey(int month) => "Print.PeriodSales.Month" + month.ToString(CultureInfo.InvariantCulture);

    /// <summary>The text of a column; the "no rep" row prints its label.</summary>
    public static string? Text(PeriodSalesPrint print, PeriodSalesRowDto row, PeriodSalesColumn column, CultureInfo culture) =>
        column == PeriodSalesColumn.Rep && row.Rep is null
            ? PrintText.Get("Print.PeriodSales.NoRep", culture)
            : PeriodSalesColumns.Text(row, column, print.View);

    /// <summary>The total row: the sum of the rows month by month (SD-BR-965).</summary>
    public static PeriodSalesRowDto Total(IReadOnlyList<PeriodSalesRowDto> rows) => new(
        null, null, null, null, null, null, rows.Sum(r => r.SalesAmt), rows.Sum(r => r.CreditAmt), rows.Sum(r => r.NetAmt),
        [.. Enumerable.Range(0, 12).Select(m => rows.Sum(r => r.MonthSalesAmts[m]))],
        [.. Enumerable.Range(0, 12).Select(m => rows.Sum(r => r.MonthCreditAmts[m]))]);
}

/// <summary>Period sales report: the HTML template as PDF.</summary>
public sealed class PeriodSalesDocument(IPdfRenderer pdf) : IPeriodSalesDocument
{
    public Task<byte[]> PdfAsync(PeriodSalesPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
