using System.Globalization;
using Microsoft.Extensions.Logging;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Quotations;
using QuotationTemplate = QuroErp.Infrastructure.Reports.Templates.Sd.Quotation;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>
/// The quotation form as PDF from the HTML template (SD-BR-659, print-documents.md). Customer templates (Reports/Custom/sd/*.frx)
/// are not printed yet: the standard template is used and a warning is logged, as for the sales order form.
/// </summary>
public sealed partial class QuotationDocument(IPdfRenderer pdf, IPrintTemplateResolver templates, ILogger<QuotationDocument> logger)
    : IQuotationDocument
{
    public Task<byte[]> QuotationPdfAsync(QuotationPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken)
    {
        if (templates.Resolve(SalesOrderDocument.ModuleCode, "quotation") is { IsCustom: true } custom)
        {
            CustomTemplateNotSupported(logger, custom.CustomPath!);
        }
        return pdf.RenderAsync(
            typeof(QuotationTemplate), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Customer template {Path} is not supported yet; printing the standard template.")]
    private static partial void CustomTemplateNotSupported(ILogger logger, string path);
}
