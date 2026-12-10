namespace QuroErp.Contracts.Sd.Reports;

/// <summary>US Sales Tax report routes (SD-UC-049): the rows as JSON and the report as PDF.</summary>
public static class SalesTaxRoutes
{
    public const string Base = "api/sd/reports/sales-tax";

    public const string Pdf = Base + ".pdf";
}

/// <summary>
/// US Sales Tax report conditions (SD-BR-982): the invoice date period (without dates the first day of the month of the end to
/// today in the company time zone), one state or every state and one tax area or every tax area.
/// </summary>
public sealed class SalesTaxQuery
{
    public DateOnly? FromDt { get; init; }

    public DateOnly? ToDt { get; init; }

    /// <summary>A state code (code STATE), or every state when empty.</summary>
    public string? StateCode { get; init; }

    /// <summary>A tax area (bc_tax_area), or every tax area when empty.</summary>
    public long? TaxAreaId { get; init; }
}

/// <summary>
/// A row of the report (SD-BR-982): a state and tax area, and for exempt sales the exemption certificate number, with the taxable
/// sales, exempt sales and tax in the base currency (SD-BR-981). Invoices count positive and Credit Memos negative. Exempt sales
/// without a tax area have no TaxAreaId.
/// </summary>
public sealed record SalesTaxRowDto(
    string StateCode, long? TaxAreaId, string? TaxAreaCode, string? TaxAreaName, string? TaxExemptionCertNo, decimal TaxableAmt,
    decimal ExemptAmt, decimal TaxAmt);

/// <summary>The rows' total.</summary>
public sealed record SalesTaxTotalDto(decimal TaxableAmt, decimal ExemptAmt, decimal TaxAmt);

/// <summary>The report (SD-BR-982): the period it used, the base currency of every amount, the rows and their total.</summary>
public sealed record SalesTaxReportDto(
    DateOnly FromDt, DateOnly ToDt, string BaseCurrencyCode, IReadOnlyList<SalesTaxRowDto> Rows, SalesTaxTotalDto Total);
