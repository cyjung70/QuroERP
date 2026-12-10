namespace QuroErp.Contracts.Sd.Reports;

/// <summary>KR sales VAT report routes (SD-UC-050): the rows as JSON, the tax invoices as CSV and the report as PDF.</summary>
public static class VatSalesRoutes
{
    public const string Base = "api/sd/reports/vat-sales";

    public const string Csv = Base + "/tax-invoices.csv";

    public const string Pdf = Base + "/print.pdf";
}

/// <summary>
/// KR sales VAT report conditions (SD-BR-983): the invoice date period, by default the quarter of today in the company time zone (a
/// missing start or end takes the quarter of the other), and one customer or every customer.
/// </summary>
public sealed class VatSalesQuery
{
    public DateOnly? FromDt { get; init; }

    public DateOnly? ToDt { get; init; }

    public long? CustomerId { get; init; }
}

/// <summary>
/// Supply amount and tax in the base currency, with the part sold to businesses (tax invoice) and to individuals (SD-BR-983).
/// </summary>
public sealed record VatSalesAmountsDto(
    decimal SupplyAmt, decimal TaxAmt, decimal BusinessSupplyAmt, decimal BusinessTaxAmt, decimal IndividualSupplyAmt, decimal IndividualTaxAmt);

/// <summary>
/// A business place (BC-BR-320) and tax kind: VAT_STANDARD (taxable), VAT_ZERO (zero rate) or VAT_EXEMPT (exempt). Every business
/// place with VAT lines in the period has the three rows.
/// </summary>
public sealed record VatSalesKindRowDto(long BusinessPlaceId, string BusinessPlaceName, string? BusinessRegNo, string TaxKind, VatSalesAmountsDto Amounts);

/// <summary>
/// A business customer's tax invoices (taxable and zero rate) of a business place: registration number, name, number of documents,
/// supply amount and tax in the base currency. A Credit Memo counts as a document with negative amounts. Individuals are left out.
/// </summary>
public sealed record VatSalesCustomerRowDto(
    long BusinessPlaceId, string BusinessPlaceName, long CustomerId, string? BusinessRegNo, string CName, int InvoiceCount,
    decimal SupplyAmt, decimal TaxAmt);

/// <summary>The customer rows' total.</summary>
public sealed record VatSalesCustomerTotalDto(int InvoiceCount, decimal SupplyAmt, decimal TaxAmt);

/// <summary>
/// The report (SD-BR-983): the period it used, the base currency of every amount, the tax kind rows with their total and the
/// customer rows with their total.
/// </summary>
public sealed record VatSalesReportDto(
    DateOnly FromDt, DateOnly ToDt, string BaseCurrencyCode, IReadOnlyList<VatSalesKindRowDto> Kinds, VatSalesAmountsDto KindTotal,
    IReadOnlyList<VatSalesCustomerRowDto> Customers, VatSalesCustomerTotalDto CustomerTotal);
