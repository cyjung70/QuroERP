namespace QuroErp.Contracts.Mm.Reports;

/// <summary>AP aging report routes (MM-UC-021).</summary>
public static class ApAgingRoutes
{
    public const string Summary = "api/mm/reports/ap-aging";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// AP aging conditions (MM-BR-971, MM-BR-972). CurDt is the as-of date, today in the company time zone without it. Days is the
/// bucket size N, 30 without it, 1 to 365 (400 SD-E-802 otherwise, as the AR aging report).
/// </summary>
public sealed class ApAgingQuery
{
    public DateOnly? CurDt { get; init; }

    public int? Days { get; init; }
}

/// <summary>Total, paid, as-of balance and the balance per aging bucket: Current, 1–N, N+1–2N, 2N+1–3N, over 3N (MM-BR-972).</summary>
public sealed record ApAgingAmountsDto(
    decimal ApAmt, decimal ClosedAmt, decimal BalAmt, decimal CurAmt, decimal OneAmt, decimal TwoAmt, decimal ThreeAmt, decimal FourAmt);

/// <summary>A vendor of one document currency, amounts in that currency (MM-BR-973, MM-BR-981).</summary>
public sealed record ApAgingRowDto(long VendorId, string VName, string CurrencyCode, ApAgingAmountsDto Amounts);

/// <summary>A currency's total of the rows (MM-BR-981).</summary>
public sealed record ApAgingCurrencyTotalDto(string CurrencyCode, ApAgingAmountsDto Amounts);

/// <summary>
/// The report: the as-of date and bucket days it used, the rows, a total per currency and the total in the base currency, each
/// document's base amount in the share of its balance (MM-BR-981).
/// </summary>
public sealed record ApAgingReportDto(
    DateOnly CurDt, int Days, string BaseCurrencyCode, IReadOnlyList<ApAgingRowDto> Rows, IReadOnlyList<ApAgingCurrencyTotalDto> CurrencyTotals,
    ApAgingAmountsDto BaseTotal);
