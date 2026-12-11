using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Mm.StockReconciliation;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>Stock reconciliation (MM-UC-019): the HTML template as PDF.</summary>
public sealed class StockReconciliationDocument(IPdfRenderer pdf) : IStockReconciliationDocument
{
    public Task<byte[]> PdfAsync(StockReconciliationPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
