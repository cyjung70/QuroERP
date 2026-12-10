using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.OpenBalance;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The columns of the open balance report PDF (SD-BR-809).</summary>
public static class OpenBalanceText
{
    /// <summary>The amount columns, in order: Invoice, Payment, Discount, Apply Credit, Balance.</summary>
    public static IReadOnlyList<string> AmountKeys { get; } =
    [
        "Print.OpenBalance.TotAmt", "Print.OpenBalance.PayAmt", "Print.OpenBalance.DcAmt", "Print.OpenBalance.CreditAmt",
        "Print.OpenBalance.BalAmt",
    ];

    public static IReadOnlyList<decimal> Amounts(OpenBalanceAmountsDto a) => [a.TotAmt, a.PayAmt, a.DcAmt, a.CreditAmt, a.BalAmt];

    /// <summary>The document type as printed: Credit Memo or Invoice.</summary>
    public static string TypeOf(string type, CultureInfo culture) =>
        PrintText.Get(type == "CM" ? "Print.OpenBalance.Type.CreditMemo" : "Print.OpenBalance.Type.Invoice", culture);
}

/// <summary>Open balance report: the HTML template as PDF (SD-BR-809).</summary>
public sealed class OpenBalanceDocument(IPdfRenderer pdf) : IOpenBalanceDocument
{
    public Task<byte[]> PdfAsync(OpenBalancePrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
