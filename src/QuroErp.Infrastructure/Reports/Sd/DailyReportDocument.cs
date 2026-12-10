using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.DailyReport;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>Daily report: the HTML template as PDF, the day's sales per customer and receipts (SD-BR-810).</summary>
public sealed class DailyReportDocument(IPdfRenderer pdf) : IDailyReportDocument
{
    public Task<byte[]> PdfAsync(DailyReportPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
