using System.Globalization;
using Microsoft.Extensions.Logging;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.CreditMemos;
using CreditMemoTemplate = QuroErp.Infrastructure.Reports.Templates.Sd.CreditMemo;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>
/// Credit Memo as PDF from the HTML template. A customer template (Reports/Custom/sd/credit-memo.frx) is not printed yet: the
/// standard template is used and a warning is logged.
/// </summary>
public sealed partial class CreditMemoDocument(IPdfRenderer pdf, IPrintTemplateResolver templates, ILogger<CreditMemoDocument> logger)
    : ICreditMemoDocument
{
    public Task<byte[]> CreditMemoPdfAsync(CreditMemoPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken)
    {
        if (templates.Resolve(SalesOrderDocument.ModuleCode, "credit-memo") is { IsCustom: true } custom)
        {
            CustomTemplateNotSupported(logger, custom.CustomPath!);
        }
        return pdf.RenderAsync(
            typeof(CreditMemoTemplate), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Customer template {Path} is not supported yet; printing the standard template.")]
    private static partial void CustomTemplateNotSupported(ILogger logger, string path);
}
