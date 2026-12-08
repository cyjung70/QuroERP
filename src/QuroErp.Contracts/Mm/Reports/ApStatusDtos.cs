namespace QuroErp.Contracts.Mm.Reports;

/// <summary>AP status report routes (MM-UC-022).</summary>
public static class ApStatusRoutes
{
    public const string Lines = "api/mm/reports/ap-status";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// AP status conditions (MM-BR-971, MM-BR-972). CurDt is the as-of date, today in the company time zone without it. Days is the
/// bucket size N, 30 without it, 1 to 365 (400 SD-E-802 otherwise, as the AR aging report).
/// </summary>
public sealed class ApStatusQuery
{
    public DateOnly? CurDt { get; init; }

    public int? Days { get; init; }
}

/// <summary>
/// A supplier invoice or Debit Memo with a balance on the as-of date (MM-BR-974). Bucket: 0 Current, 1 for 1–N, 2 for N+1–2N,
/// 3 for 2N+1–3N, 4 over 3N (MM-BR-972). Type is INV or DM; a Debit Memo's amounts are negative. RefNo is the vendor's invoice
/// number. Aging is the days past the due date. Amounts are in the document's currency.
/// </summary>
public sealed record ApStatusRowDto(
    long SupplierInvoiceId, int Bucket, string Type, DateOnly InvoiceDt, string InvoiceNo, long VendorId, string VName, string RefNo,
    DateOnly DueDt, int Aging, string CurrencyCode, decimal TotAmt, decimal BalAmt);

/// <summary>A currency's total and as-of balance, or the base currency's (MM-BR-981).</summary>
public sealed record ApStatusTotalDto(string CurrencyCode, decimal TotAmt, decimal BalAmt);

/// <summary>
/// The report: the as-of date and bucket days it used, the rows, a total per currency and the total in the base currency, each
/// document's base amount in the share of its balance (MM-BR-981).
/// </summary>
public sealed record ApStatusReportDto(
    DateOnly CurDt, int Days, string BaseCurrencyCode, IReadOnlyList<ApStatusRowDto> Rows, IReadOnlyList<ApStatusTotalDto> CurrencyTotals,
    ApStatusTotalDto BaseTotal);
