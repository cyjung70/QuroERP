using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Mm.ApStatus;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>The texts of the AP status report PDF (MM-BR-972, MM-BR-974).</summary>
public static class ApStatusText
{
    /// <summary>MM-BR-972: the title of a bucket for N days: Current, 1–N, N+1–2N, 2N+1–3N, over 3N.</summary>
    public static string BucketTitle(int bucket, int days, CultureInfo culture) => bucket switch
    {
        0 => PrintText.Get("Print.ApStatus.Current", culture),
        1 => Range(1, days, culture),
        2 => Range(days + 1, 2 * days, culture),
        3 => Range(2 * days + 1, 3 * days, culture),
        _ => string.Format(culture, PrintText.Get("Print.ApStatus.Over", culture), 3 * days),
    };

    private static string Range(int from, int to, CultureInfo culture) => string.Create(culture, $"{from}–{to}");
}

/// <summary>AP status report: the HTML template as PDF (MM-BR-974).</summary>
public sealed class ApStatusDocument(IPdfRenderer pdf) : IApStatusDocument
{
    public Task<byte[]> PdfAsync(ApStatusPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
