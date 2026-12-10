using System.Globalization;
using System.Text;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.VatSales;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The columns of the KR sales VAT report, shared by the PDF and the CSV (SD-BR-983, SD-BR-984).</summary>
public static class VatSalesText
{
    /// <summary>The amount columns of the tax kind rows, in order.</summary>
    public static IReadOnlyList<string> AmountKeys { get; } =
    [
        "Print.VatSales.SupplyAmt", "Print.VatSales.TaxAmt", "Print.VatSales.BusinessSupplyAmt", "Print.VatSales.BusinessTaxAmt",
        "Print.VatSales.IndividualSupplyAmt", "Print.VatSales.IndividualTaxAmt",
    ];

    /// <summary>The columns of the customer rows, in order.</summary>
    public static IReadOnlyList<string> CustomerKeys { get; } =
    [
        "Print.VatSales.BusinessPlace", "Print.VatSales.BusinessRegNo", "Print.VatSales.CName", "Print.VatSales.InvoiceCount",
        "Print.VatSales.SupplyAmt", "Print.VatSales.TaxAmt",
    ];

    /// <summary>The columns of the tax invoice CSV (SD-BR-984), in order.</summary>
    public static IReadOnlyList<string> TaxInvoiceKeys { get; } =
    [
        "Print.VatSales.DnDt", "Print.VatSales.DnNo", "Print.VatSales.BusinessRegNo", "Print.VatSales.CName", "Print.VatSales.CeoName",
        "Print.VatSales.SupplyAmt", "Print.VatSales.TaxAmt", "Print.VatSales.Items",
    ];

    public static IReadOnlyList<decimal> Amounts(VatSalesAmountsDto a) =>
        [a.SupplyAmt, a.TaxAmt, a.BusinessSupplyAmt, a.BusinessTaxAmt, a.IndividualSupplyAmt, a.IndividualTaxAmt];

    /// <summary>The tax kind as printed: taxable, zero rate or exempt.</summary>
    public static string KindOf(string taxKind, CultureInfo culture) => PrintText.Get(taxKind switch
    {
        TaxKind.VatZero => "Print.VatSales.Kind.Zero",
        TaxKind.VatExempt => "Print.VatSales.Kind.Exempt",
        _ => "Print.VatSales.Kind.Standard",
    }, culture);

    /// <summary>The item summary of a tax invoice: the first item, and "and n more" when it has other lines.</summary>
    public static string ItemsOf(VatSalesTaxInvoice invoice, CultureInfo culture)
    {
        var first = invoice.ItemName ?? string.Empty;
        return invoice.OtherItemCount <= 0
            ? first
            : string.Format(culture, PrintText.Get("Print.VatSales.ItemsMore", culture), first, invoice.OtherItemCount);
    }
}

/// <summary>KR sales VAT report: the HTML template as PDF, and the tax invoices as CSV (SD-BR-983, SD-BR-984).</summary>
public sealed class VatSalesDocument(IPdfRenderer pdf) : IVatSalesDocument
{
    public Task<byte[]> PdfAsync(VatSalesPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);

    /// <summary>
    /// A title row, then a row per tax invoice: date, invoice number, the customer's registration number, name and representative,
    /// supply amount, tax and the item summary (SD-BR-984). Dates are yyyy-MM-dd and amounts plain invariant numbers so a
    /// spreadsheet reads them. UTF-8 with a byte order mark, so a spreadsheet reads Korean names.
    /// </summary>
    public byte[] Csv(IReadOnlyList<VatSalesTaxInvoice> taxInvoices, CultureInfo culture)
    {
        var text = new StringBuilder();
        Line(text, VatSalesText.TaxInvoiceKeys.Select(key => PrintText.Get(key, culture)));
        foreach (var t in taxInvoices)
        {
            Line(text,
            [
                t.DnDt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), t.DnNo, t.BusinessRegNo, t.CName, t.CeoName,
                t.SupplyAmt.ToString(CultureInfo.InvariantCulture), t.TaxAmt.ToString(CultureInfo.InvariantCulture),
                VatSalesText.ItemsOf(t, culture),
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
