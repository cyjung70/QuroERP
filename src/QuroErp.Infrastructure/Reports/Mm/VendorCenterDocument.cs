using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Mm.VendorCenter;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>Vendor center: the HTML template as PDF (MM-BR-977).</summary>
public sealed class VendorCenterDocument(IPdfRenderer pdf) : IVendorCenterDocument
{
    public Task<byte[]> PdfAsync(VendorCenterPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
