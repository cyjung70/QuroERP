using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.SalesAnalysis;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The cells of the sales analysis, shared by the PDF and the sheet so both show the same values.</summary>
public static class SalesAnalysisCells
{
    /// <summary>A cell as printed text: a number with its decimals, a resource key in the user's language, or the text itself.</summary>
    public static string? Text(object? cell, CultureInfo culture) => cell switch
    {
        SalesAnalysisNumber n => n.Value.ToString("N" + n.Decimals.ToString(CultureInfo.InvariantCulture), culture),
        SalesAnalysisText t => PrintText.Get(t.Key, culture),
        _ => cell?.ToString(),
    };

    /// <summary>A cell as a sheet value: a number stays a number, everything else is its printed text.</summary>
    public static object? Value(object? cell, CultureInfo culture) => cell is SalesAnalysisNumber n ? n.Value : Text(cell, culture);
}

/// <summary>A sales analysis view: the HTML template as PDF, and the same rows as one XLSX sheet (SD-BR-969).</summary>
public sealed class SalesAnalysisDocument(IPdfRenderer pdf, IExcelWriter excel) : ISalesAnalysisDocument
{
    public Task<byte[]> PdfAsync(SalesAnalysisPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);

    public byte[] Excel(SalesAnalysisPrint print, CultureInfo culture)
    {
        string T(string key) => PrintText.Get(key, culture);
        var rows = print.Rows.Concat(print.Total is { } total ? [total] : [])
            .Select(r => (IReadOnlyList<object?>)[.. r.Cells.Select(c => SalesAnalysisCells.Value(c, culture))])
            .ToList();
        return excel.Write(new ExcelSheet(
            T(print.TitleKey),
            [.. print.Conditions.Select(c => new ExcelField(T(c.LabelKey), c.Value))],
            [.. print.Columns.Select(c => new ExcelColumn(T(c.LabelKey), c.Number ? c.Decimals : null))],
            rows));
    }
}
