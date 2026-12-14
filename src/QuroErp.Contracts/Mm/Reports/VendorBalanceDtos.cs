namespace QuroErp.Contracts.Mm.Reports;

/// <summary>Vendor balance report routes (MM-UC-016 summary, MM-UC-023 detail).</summary>
public static class VendorBalanceRoutes
{
    public const string Summary = "api/mm/reports/vendor-balance";

    public const string Detail = "api/mm/reports/vendor-balance-detail";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// Vendor balance conditions (MM-BR-975, MM-BR-978, MM-BR-981). FromDt and ToDt are the supplier invoice date period: without them
/// 120 days before the end to today in the company time zone. VName is the start of the vendor name. CurrencyCode limits the rows
/// to one document currency; without it every currency. VendorIds limits the detail to those vendors; the summary ignores it.
/// </summary>
public sealed class VendorBalanceQuery
{
    public DateOnly? FromDt { get; init; }

    public DateOnly? ToDt { get; init; }

    public string? VName { get; init; }

    public string? CurrencyCode { get; init; }

    public long[]? VendorIds { get; init; }
}

/// <summary>Total, paid and current balance (MM-BR-975).</summary>
public sealed record VendorBalanceAmountsDto(decimal TotAmt, decimal ClsAmt, decimal BalAmt);

/// <summary>A vendor of one document currency with the balance of its open supplier invoices in that currency (MM-BR-978, MM-BR-981).</summary>
public sealed record VendorBalanceRowDto(long VendorId, string VName, string CurrencyCode, decimal BalAmt);

/// <summary>
/// A supplier invoice of the detail whose current balance is not 0 (MM-BR-975): Type INV or DM (a Debit Memo, whose amounts are
/// negative), InvoiceNo our number, RefNo the vendor's invoice number, RunAmt the vendor's running balance in the currency.
/// </summary>
public sealed record VendorBalanceDetailRowDto(
    long SupplierInvoiceId, long VendorId, string VName, string Type, DateOnly InvoiceDt, string InvoiceNo, string RefNo, DateOnly DueDt,
    string CurrencyCode, VendorBalanceAmountsDto Amounts, decimal RunAmt);

/// <summary>A currency's total of the rows (MM-BR-981).</summary>
public sealed record VendorBalanceCurrencyTotalDto(string CurrencyCode, VendorBalanceAmountsDto Amounts);

/// <summary>
/// The report: the period it used, the rows, a total per currency and the total in the base currency, each document's base
/// amount in the share of its balance (MM-BR-981).
/// </summary>
public sealed record VendorBalanceReportDto<TRow>(
    DateOnly FromDt, DateOnly ToDt, string BaseCurrencyCode, IReadOnlyList<TRow> Rows,
    IReadOnlyList<VendorBalanceCurrencyTotalDto> CurrencyTotals, VendorBalanceAmountsDto BaseTotal);
