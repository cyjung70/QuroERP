using System.Globalization;
using System.Text;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Bc.Tax;
using Template = QuroErp.Infrastructure.Reports.Templates.Mm.VatPurchase;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>The columns of the KR purchase VAT report, shared by the PDF and the CSV (MM-BR-982).</summary>
public static class VatPurchaseText
{
    /// <summary>The amount columns of the tax kind rows, in order.</summary>
    public static IReadOnlyList<string> AmountKeys { get; } =
    [
        "Print.VatPurchase.SupplyAmt", "Print.VatPurchase.TaxAmt", "Print.VatPurchase.DeductibleTaxAmt",
        "Print.VatPurchase.NonDeductibleTaxAmt",
    ];

    /// <summary>The columns of the vendor rows, in order.</summary>
    public static IReadOnlyList<string> VendorKeys { get; } =
    [
        "Print.VatPurchase.BusinessPlace", "Print.VatPurchase.BusinessRegNo", "Print.VatPurchase.VName", "Print.VatPurchase.InvoiceCount",
        "Print.VatPurchase.SupplyAmt", "Print.VatPurchase.TaxAmt",
    ];

    public static IReadOnlyList<decimal> Amounts(VatPurchaseAmountsDto a) => [a.SupplyAmt, a.TaxAmt, a.DeductibleTaxAmt, a.NonDeductibleTaxAmt];

    /// <summary>The tax kind as printed: taxable, zero rate or exempt.</summary>
    public static string KindOf(string taxKind, CultureInfo culture) => PrintText.Get(taxKind switch
    {
        TaxKind.VatZero => "Print.VatPurchase.Kind.Zero",
        TaxKind.VatExempt => "Print.VatPurchase.Kind.Exempt",
        _ => "Print.VatPurchase.Kind.Standard",
    }, culture);
}

/// <summary>KR purchase VAT report: the HTML template as PDF, and the vendor rows as CSV (MM-BR-982).</summary>
public sealed class VatPurchaseDocument(IPdfRenderer pdf) : IVatPurchaseDocument
{
    public Task<byte[]> PdfAsync(VatPurchasePrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);

    /// <summary>
    /// A title row, then a row per vendor and business place: business place, registration number, name, number of documents,
    /// supply amount and tax. Amounts are plain invariant numbers so a spreadsheet reads them as numbers. UTF-8 with a byte order
    /// mark, so a spreadsheet reads Korean names.
    /// </summary>
    public byte[] Csv(VatPurchaseReportDto report, CultureInfo culture)
    {
        var text = new StringBuilder();
        Line(text, VatPurchaseText.VendorKeys.Select(key => PrintText.Get(key, culture)));
        foreach (var v in report.Vendors)
        {
            Line(text,
            [
                v.BusinessPlaceName, v.BusinessRegNo, v.VName, v.InvoiceCount.ToString(CultureInfo.InvariantCulture),
                v.SupplyAmt.ToString(CultureInfo.InvariantCulture), v.TaxAmt.ToString(CultureInfo.InvariantCulture),
            ]);
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    // RFC 4180: a value with a comma, quote or line break is quoted, its quotes doubled. A text starting with =, + or @ gets a
    // leading quote so a spreadsheet does not run it as a formula; a negative amount keeps its minus sign
    private static void Line(StringBuilder text, IEnumerable<string?> values)
    {
        text.Append(string.Join(',', values.Select(Field)));
        text.Append("\r\n");
    }

    private static string Field(string? value)
    {
        var v = value ?? string.Empty;
        if (v.Length > 0 && "=+@".Contains(v[0], StringComparison.Ordinal))
        {
            v = "'" + v;
        }
        return v.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : v;
    }
}
