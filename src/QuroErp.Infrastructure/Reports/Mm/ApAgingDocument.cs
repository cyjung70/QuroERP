using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Mm.ApAging;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>The columns of the AP aging report PDF (MM-BR-972, MM-BR-973).</summary>
public static class ApAgingText
{
    /// <summary>The total, paid and balance columns.</summary>
    public static IReadOnlyList<string> AmountKeys { get; } = ["Print.ApAging.ApAmt", "Print.ApAging.ClosedAmt", "Print.ApAging.BalAmt"];

    /// <summary>MM-BR-972: the bucket titles for N days: Current, 1–N, N+1–2N, 2N+1–3N, over 3N.</summary>
    public static IReadOnlyList<string> BucketTitles(int days, CultureInfo culture) =>
    [
        PrintText.Get("Print.ApAging.Current", culture),
        Range(1, days, culture),
        Range(days + 1, 2 * days, culture),
        Range(2 * days + 1, 3 * days, culture),
        string.Format(culture, PrintText.Get("Print.ApAging.Over", culture), 3 * days),
    ];

    /// <summary>The amount columns in order: total, paid, balance, then the buckets.</summary>
    public static IReadOnlyList<decimal> Values(ApAgingAmountsDto a) =>
        [a.ApAmt, a.ClosedAmt, a.BalAmt, a.CurAmt, a.OneAmt, a.TwoAmt, a.ThreeAmt, a.FourAmt];

    private static string Range(int from, int to, CultureInfo culture) => string.Create(culture, $"{from}–{to}");
}

/// <summary>AP aging report: the HTML template as PDF (MM-BR-973).</summary>
public sealed class ApAgingDocument(IPdfRenderer pdf) : IApAgingDocument
{
    public Task<byte[]> PdfAsync(ApAgingPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
