using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.SalesTax;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>US Sales Tax report: the HTML template as PDF (SD-BR-982).</summary>
public sealed class SalesTaxDocument(IPdfRenderer pdf) : ISalesTaxDocument
{
    public Task<byte[]> PdfAsync(SalesTaxPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
