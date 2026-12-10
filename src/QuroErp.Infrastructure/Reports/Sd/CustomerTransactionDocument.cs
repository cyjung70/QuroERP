using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.CustomerTransaction;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The words of the customer transaction report PDF (SD-BR-808).</summary>
public static class CustomerTransactionText
{
    /// <summary>The document type as printed: sales order, invoice, Credit Memo or receipt.</summary>
    public static string TypeOf(string transType, CultureInfo culture) =>
        PrintText.Get("Print.CustomerTransaction.Type." + transType, culture);
}

/// <summary>Customer transaction report: the HTML template as PDF (SD-BR-808).</summary>
public sealed class CustomerTransactionDocument(IPdfRenderer pdf) : ICustomerTransactionDocument
{
    public Task<byte[]> PdfAsync(CustomerTransactionPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
