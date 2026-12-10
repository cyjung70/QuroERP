using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.CustomerPayment;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>Customer payment list: the HTML template as PDF (SD-BR-806).</summary>
public sealed class CustomerPaymentDocument(IPdfRenderer pdf) : ICustomerPaymentDocument
{
    public Task<byte[]> PdfAsync(CustomerPaymentPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
