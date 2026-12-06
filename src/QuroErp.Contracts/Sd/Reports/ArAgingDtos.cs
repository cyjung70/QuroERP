namespace QuroErp.Contracts.Sd.Reports;

/// <summary>AR aging report routes (SD-UC-032 summary, SD-UC-033 detail).</summary>
public static class ArAgingRoutes
{
    public const string Summary = "api/sd/reports/ar-aging";

    public const string Detail = "api/sd/reports/ar-aging-detail";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// AR aging conditions (SD-BR-802, SD-BR-803, SD-BR-821). CurDt is the as-of date, today in the company time zone without it.
/// Days is the bucket size N, 30 without it, 1 to 365 (400 SD-E-802 otherwise). CurrencyCode limits the rows to one document
/// currency; without it every currency. CustomerId limits the detail to one customer; the summary ignores it.
/// </summary>
public sealed class ArAgingQuery
{
    public DateOnly? CurDt { get; init; }

    public int? Days { get; init; }

    public string? CurrencyCode { get; init; }

    public long? CustomerId { get; init; }
}

/// <summary>Total, cleared, as-of balance and the balance per aging bucket: Current, 1–N, N+1–2N, 2N+1–3N, over 3N (SD-BR-802).</summary>
public sealed record ArAgingAmountsDto(
    decimal ArAmt, decimal ClosedAmt, decimal BalAmt, decimal CurAmt, decimal OneAmt, decimal TwoAmt, decimal ThreeAmt, decimal FourAmt);

/// <summary>A customer of one document currency, amounts in that currency (SD-BR-803, SD-BR-821).</summary>
public sealed record ArAgingRowDto(long CustomerId, string CName, string CurrencyCode, ArAgingAmountsDto Amounts);

/// <summary>
/// A document of the detail with a balance on the as-of date (SD-BR-803): Type is the invoice type (CM for a Credit Memo, whose
/// amounts are negative), Days the age from the due date (an invoice) or the document date (a Credit Memo).
/// </summary>
public sealed record ArAgingDetailRowDto(
    long SalesInvoiceId, long CustomerId, string CName, string Type, string DnNo, DateOnly DnDt, DateOnly? DueDt, int Days,
    string CurrencyCode, ArAgingAmountsDto Amounts);

/// <summary>A currency's total of the rows (SD-BR-821).</summary>
public sealed record ArAgingCurrencyTotalDto(string CurrencyCode, ArAgingAmountsDto Amounts);

/// <summary>
/// The report: the as-of date and bucket days it used, the rows, a total per currency and the total in the base currency, each
/// document's base amount in the share of its balance (SD-BR-821).
/// </summary>
public sealed record ArAgingReportDto<TRow>(
    DateOnly CurDt, int Days, string BaseCurrencyCode, IReadOnlyList<TRow> Rows, IReadOnlyList<ArAgingCurrencyTotalDto> CurrencyTotals,
    ArAgingAmountsDto BaseTotal);
