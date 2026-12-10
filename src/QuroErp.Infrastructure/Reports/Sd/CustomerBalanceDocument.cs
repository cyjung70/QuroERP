using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.CustomerBalance;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The columns of the customer balance report PDF (SD-BR-805).</summary>
public static class CustomerBalanceText
{
    /// <summary>The detail's text columns after the currency, in order.</summary>
    public static IReadOnlyList<string> DetailTextKeys { get; } =
        ["Print.CustomerBalance.CName", "Print.CustomerBalance.Type", "Print.CustomerBalance.DnDt", "Print.CustomerBalance.DnNo"];

    /// <summary>The detail's amount columns, in order, without the running balance.</summary>
    public static IReadOnlyList<string> DetailAmountKeys { get; } =
    [
        "Print.CustomerBalance.TotAmt", "Print.CustomerBalance.BalAmt", "Print.CustomerBalance.RcptAmt", "Print.CustomerBalance.DcAmt",
        "Print.CustomerBalance.CreditAmt",
    ];

    public static IReadOnlyList<decimal> Amounts(CustomerBalanceAmountsDto a) => [a.TotAmt, a.BalAmt, a.RcptAmt, a.DcAmt, a.CreditAmt];

    /// <summary>The document type as printed: Credit Memo or Invoice.</summary>
    public static string TypeOf(string type, CultureInfo culture) =>
        PrintText.Get(type == "CM" ? "Print.CustomerBalance.Type.CreditMemo" : "Print.CustomerBalance.Type.Invoice", culture);

    public static IReadOnlyList<string?> Texts(CustomerBalanceDetailRowDto r, CultureInfo culture) =>
        [r.CName, TypeOf(r.Type, culture), r.DnDt.ToString("d", culture), r.DnNo];

    public static string Title(CustomerBalancePrint print) =>
        print.Detail ? "Print.CustomerBalance.Title.Detail" : "Print.CustomerBalance.Title";
}

/// <summary>Customer balance report: the HTML template as PDF (SD-BR-805).</summary>
public sealed class CustomerBalanceDocument(IPdfRenderer pdf) : ICustomerBalanceDocument
{
    public Task<byte[]> PdfAsync(CustomerBalancePrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
