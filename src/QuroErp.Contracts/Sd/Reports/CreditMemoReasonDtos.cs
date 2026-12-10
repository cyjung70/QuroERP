namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Credit Memo reason report routes (SD-UC-010).</summary>
public static class CreditMemoReasonRoutes
{
    public const string Base = "api/sd/reports/credit-memo-reason";

    public const string PdfSuffix = ".pdf";

    public const string XlsxSuffix = ".xlsx";
}

/// <summary>
/// Credit Memo reason conditions (SD-BR-964). FromDt and ToDt are the Credit Memo date period: without them 60 days ago to today
/// in the company time zone. CName is the start of the customer name.
/// </summary>
public sealed class CreditMemoReasonQuery
{
    public DateOnly? FromDt { get; init; }

    public DateOnly? ToDt { get; init; }

    public string? CName { get; init; }
}

/// <summary>
/// A customer of the Credit Memo reason report (SD-BR-964): how many of its Credit Memos have each of the eight reasons
/// (SD-BR-208: CmReason01 Broken … CmReason08 Exchange) and the Credit Memos' supply amount, positive, in the base currency
/// (SD-BR-981).
/// </summary>
public sealed record CreditMemoReasonRowDto(
    long CustomerId, string CName, int CmReason01, int CmReason02, int CmReason03, int CmReason04, int CmReason05, int CmReason06,
    int CmReason07, int CmReason08, decimal CmAmt);
