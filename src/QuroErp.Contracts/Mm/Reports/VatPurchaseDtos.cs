namespace QuroErp.Contracts.Mm.Reports;

/// <summary>KR purchase VAT report routes (MM-UC-029): the rows as JSON, the vendor rows as CSV and the report as PDF.</summary>
public static class VatPurchaseRoutes
{
    public const string Base = "api/mm/reports/vat-purchase";

    public const string Csv = Base + ".csv";

    public const string Pdf = Base + "/print.pdf";
}

/// <summary>
/// KR purchase VAT report conditions (MM-BR-982): the supplier invoice date period, by default the quarter of today in the company
/// time zone (a missing start or end takes the quarter of the other), and one vendor or every vendor.
/// </summary>
public sealed class VatPurchaseQuery
{
    public DateOnly? FromDt { get; init; }

    public DateOnly? ToDt { get; init; }

    public long? VendorId { get; init; }
}

/// <summary>Supply amount and tax in the base currency, the tax split into deductible and non-deductible (MM-BR-982).</summary>
public sealed record VatPurchaseAmountsDto(decimal SupplyAmt, decimal TaxAmt, decimal DeductibleTaxAmt, decimal NonDeductibleTaxAmt);

/// <summary>
/// A business place (BC-BR-320) and tax kind: VAT_STANDARD (taxable), VAT_ZERO (zero rate) or VAT_EXEMPT (exempt). Every business
/// place with VAT lines in the period has the three rows.
/// </summary>
public sealed record VatPurchaseKindRowDto(
    long BusinessPlaceId, string BusinessPlaceName, string? BusinessRegNo, string TaxKind, VatPurchaseAmountsDto Amounts);

/// <summary>
/// A vendor's tax invoices (taxable and zero rate) of a business place: registration number, name, number of documents, supply
/// amount and tax in the base currency. A Debit Memo counts as a document with negative amounts.
/// </summary>
public sealed record VatPurchaseVendorRowDto(
    long BusinessPlaceId, string BusinessPlaceName, long VendorId, string? BusinessRegNo, string VName, int InvoiceCount,
    decimal SupplyAmt, decimal TaxAmt);

/// <summary>The vendor rows' total.</summary>
public sealed record VatPurchaseVendorTotalDto(int InvoiceCount, decimal SupplyAmt, decimal TaxAmt);

/// <summary>
/// The report (MM-BR-982): the period it used, the base currency of every amount, the tax kind rows with their total and the vendor
/// rows with their total.
/// </summary>
public sealed record VatPurchaseReportDto(
    DateOnly FromDt, DateOnly ToDt, string BaseCurrencyCode, IReadOnlyList<VatPurchaseKindRowDto> Kinds, VatPurchaseAmountsDto KindTotal,
    IReadOnlyList<VatPurchaseVendorRowDto> Vendors, VatPurchaseVendorTotalDto VendorTotal);
