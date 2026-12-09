using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.ArStatus;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The texts of the AR status report PDF (SD-BR-802, SD-BR-804).</summary>
public static class ArStatusText
{
    /// <summary>SD-BR-802: the title of a bucket for N days: Current, 1–N, N+1–2N, 2N+1–3N, over 3N.</summary>
    public static string BucketTitle(int bucket, int days, CultureInfo culture) => bucket switch
    {
        0 => PrintText.Get("Print.ArStatus.Current", culture),
        1 => Range(1, days, culture),
        2 => Range(days + 1, 2 * days, culture),
        3 => Range(2 * days + 1, 3 * days, culture),
        _ => string.Format(culture, PrintText.Get("Print.ArStatus.Over", culture), 3 * days),
    };

    private static string Range(int from, int to, CultureInfo culture) => string.Create(culture, $"{from}–{to}");
}

/// <summary>AR status report: the HTML template as PDF (SD-BR-804).</summary>
public sealed class ArStatusDocument(IPdfRenderer pdf) : IArStatusDocument
{
    public Task<byte[]> PdfAsync(ArStatusPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
