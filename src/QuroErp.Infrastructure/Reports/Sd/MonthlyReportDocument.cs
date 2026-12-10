using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.MonthlyReport;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>Monthly report: the HTML template as PDF (SD-BR-811).</summary>
public sealed class MonthlyReportDocument(IPdfRenderer pdf) : IMonthlyReportDocument
{
    public Task<byte[]> PdfAsync(MonthlyReportPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
