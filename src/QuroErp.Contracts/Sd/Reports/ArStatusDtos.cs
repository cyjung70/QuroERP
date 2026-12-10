namespace QuroErp.Contracts.Sd.Reports;

/// <summary>AR status report routes (SD-UC-034).</summary>
public static class ArStatusRoutes
{
    public const string Lines = "api/sd/reports/ar-status";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// AR status conditions (SD-BR-802, SD-BR-804, SD-BR-821). CurDt is the as-of date, today in the company time zone without it. Days
/// is the bucket size N, 30 without it, 1 to 365 (400 SD-E-802 otherwise). CurrencyCode limits the rows to one document currency;
/// without it every currency.
/// </summary>
public sealed class ArStatusQuery
{
    public DateOnly? CurDt { get; init; }

    public int? Days { get; init; }

    public string? CurrencyCode { get; init; }
}

/// <summary>
/// An invoice or Credit Memo with a balance on the as-of date (SD-BR-804). Bucket: 0 Current, 1 for 1–N, 2 for N+1–2N, 3 for
/// 2N+1–3N, 4 over 3N (SD-BR-802). Type is the invoice type (CM for a Credit Memo, whose amounts are negative). Aging is the days
/// from the due date (an invoice) or the document date (a Credit Memo). Amounts are in the document's currency.
/// </summary>
public sealed record ArStatusRowDto(
    long SalesInvoiceId, int Bucket, string Type, DateOnly DnDt, string DnNo, long CustomerId, string CName, DateOnly? DueDt, int Aging,
    string CurrencyCode, decimal TotAmt, decimal BalAmt);

/// <summary>A currency's total and as-of balance, or the base currency's (SD-BR-821).</summary>
public sealed record ArStatusTotalDto(string CurrencyCode, decimal TotAmt, decimal BalAmt);

/// <summary>
/// The report: the as-of date and bucket days it used, the rows, a total per currency and the total in the base currency, each
/// document's base amount in the share of its balance (SD-BR-821).
/// </summary>
public sealed record ArStatusReportDto(
    DateOnly CurDt, int Days, string BaseCurrencyCode, IReadOnlyList<ArStatusRowDto> Rows, IReadOnlyList<ArStatusTotalDto> CurrencyTotals,
    ArStatusTotalDto BaseTotal);
