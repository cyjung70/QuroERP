using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Mm.ItemTransactions;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>Item transaction report: the HTML template as PDF (MM-UC-025).</summary>
public sealed class ItemTransactionDocument(IPdfRenderer pdf) : IItemTransactionDocument
{
    public Task<byte[]> PdfAsync(ItemTransactionPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
