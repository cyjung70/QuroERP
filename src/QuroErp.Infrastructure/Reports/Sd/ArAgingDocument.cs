using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.ArAging;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The columns of the AR aging report PDF (SD-BR-802, SD-BR-803).</summary>
public static class ArAgingText
{
    /// <summary>The summary's total, cleared and balance columns.</summary>
    public static IReadOnlyList<string> AmountKeys { get; } = ["Print.ArAging.ArAmt", "Print.ArAging.ClosedAmt", "Print.ArAging.BalAmt"];

    /// <summary>The detail's text columns, in order.</summary>
    public static IReadOnlyList<string> DetailTextKeys { get; } =
    [
        "Print.ArAging.CName", "Print.ArAging.Type", "Print.ArAging.DnDt", "Print.ArAging.DnNo", "Print.ArAging.DueDt",
    ];

    /// <summary>SD-BR-802: the bucket titles for N days: Current, 1–N, N+1–2N, 2N+1–3N, over 3N.</summary>
    public static IReadOnlyList<string> BucketTitles(int days, CultureInfo culture) =>
    [
        PrintText.Get("Print.ArAging.Current", culture),
        Range(1, days, culture),
        Range(days + 1, 2 * days, culture),
        Range(2 * days + 1, 3 * days, culture),
        string.Format(culture, PrintText.Get("Print.ArAging.Over", culture), 3 * days),
    ];

    public static IReadOnlyList<decimal> Amounts(ArAgingAmountsDto a) => [a.ArAmt, a.ClosedAmt, a.BalAmt];

    public static IReadOnlyList<decimal> Buckets(ArAgingAmountsDto a) => [a.CurAmt, a.OneAmt, a.TwoAmt, a.ThreeAmt, a.FourAmt];

    /// <summary>The document type as printed: Credit Memo or Invoice.</summary>
    public static string TypeOf(string type, CultureInfo culture) =>
        PrintText.Get(type == "CM" ? "Print.ArAging.Type.CreditMemo" : "Print.ArAging.Type.Invoice", culture);

    public static IReadOnlyList<string?> Texts(ArAgingDetailRowDto r, CultureInfo culture) =>
        [r.CName, TypeOf(r.Type, culture), r.DnDt.ToString("d", culture), r.DnNo, r.DueDt?.ToString("d", culture)];

    public static string Title(ArAgingPrint print) => print.Detail ? "Print.ArAging.Title.Detail" : "Print.ArAging.Title";

    private static string Range(int from, int to, CultureInfo culture) => string.Create(culture, $"{from}–{to}");
}

/// <summary>AR aging report: the HTML template as PDF (SD-BR-803).</summary>
public sealed class ArAgingDocument(IPdfRenderer pdf) : IArAgingDocument
{
    public Task<byte[]> PdfAsync(ArAgingPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
