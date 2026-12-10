using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Mm.VendorTransaction;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>The words of the vendor transaction report PDF (MM-BR-976).</summary>
public static class VendorTransactionText
{
    /// <summary>The document type as printed: purchase order, goods receipt, supplier invoice, vendor return or payment.</summary>
    public static string TypeOf(string transType, CultureInfo culture) =>
        PrintText.Get("Print.VendorTransaction.Type." + transType, culture);
}

/// <summary>Vendor transaction report: the HTML template as PDF (MM-BR-976).</summary>
public sealed class VendorTransactionDocument(IPdfRenderer pdf) : IVendorTransactionDocument
{
    public Task<byte[]> PdfAsync(VendorTransactionPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
