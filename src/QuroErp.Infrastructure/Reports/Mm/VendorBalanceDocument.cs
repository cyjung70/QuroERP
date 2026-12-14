using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Mm.VendorBalance;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>The columns of the vendor balance report PDF (MM-BR-975, MM-BR-978).</summary>
public static class VendorBalanceText
{
    /// <summary>The detail's text columns, in order.</summary>
    public static IReadOnlyList<string> DetailTextKeys { get; } =
    [
        "Print.VendorBalance.VName", "Print.VendorBalance.Type", "Print.VendorBalance.InvoiceDt", "Print.VendorBalance.InvoiceNo",
        "Print.VendorBalance.RefNo", "Print.VendorBalance.DueDt",
    ];

    /// <summary>The detail's amount columns, in order: total, paid, balance and the vendor's running balance.</summary>
    public static IReadOnlyList<string> DetailAmountKeys { get; } =
    [
        "Print.VendorBalance.TotAmt", "Print.VendorBalance.ClsAmt", "Print.VendorBalance.BalAmt", "Print.VendorBalance.RunAmt",
    ];

    /// <summary>The document type as printed: Debit Memo or Invoice.</summary>
    public static string TypeOf(string type, CultureInfo culture) =>
        PrintText.Get(type == "DM" ? "Print.VendorBalance.Type.DebitMemo" : "Print.VendorBalance.Type.Invoice", culture);

    public static IReadOnlyList<string?> Texts(VendorBalanceDetailRowDto r, CultureInfo culture) =>
        [r.VName, TypeOf(r.Type, culture), r.InvoiceDt.ToString("d", culture), r.InvoiceNo, r.RefNo, r.DueDt.ToString("d", culture)];

    public static IReadOnlyList<decimal> Amounts(VendorBalanceDetailRowDto r) =>
        [r.Amounts.TotAmt, r.Amounts.ClsAmt, r.Amounts.BalAmt, r.RunAmt];

    /// <summary>A total row's amounts under the detail's columns; the running balance column stays empty.</summary>
    public static IReadOnlyList<decimal> Amounts(VendorBalanceAmountsDto a) => [a.TotAmt, a.ClsAmt, a.BalAmt];

    public static string Title(VendorBalancePrint print) => print.Detail ? "Print.VendorBalance.Title.Detail" : "Print.VendorBalance.Title";
}

/// <summary>Vendor balance report: the HTML template as PDF (MM-BR-975, MM-BR-978).</summary>
public sealed class VendorBalanceDocument(IPdfRenderer pdf) : IVendorBalanceDocument
{
    public Task<byte[]> PdfAsync(VendorBalancePrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
