namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Daily report routes (SD-UC-042).</summary>
public static class DailyReportRoutes
{
    public const string Report = "api/sd/reports/daily";

    public const string PdfSuffix = ".pdf";
}

/// <summary>Daily report conditions (SD-BR-810). CurDt is the document date, today in the company time zone without it.</summary>
public sealed class DailyReportQuery
{
    public DateOnly? CurDt { get; init; }
}

/// <summary>
/// A document of the day (SD-BR-810). TransType: IV invoice, CM Credit Memo (negative), GR goods receipt, PY payment, CR receipt.
/// The partner is the customer (IV, CM, CR) or the vendor (GR, PY). The amount is in the document's currency.
/// </summary>
public sealed record DailyReportRowDto(
    string TransType, long DocumentId, string TransNo, long PartnerId, string PartnerName, string CurrencyCode, decimal Amount);

/// <summary>A customer's sales of the day in one currency: invoices, Credit Memos (negative) and their sum (SD-BR-810).</summary>
public sealed record DailyReportSalesDto(
    long CustomerId, string CName, string CurrencyCode, decimal InvoiceAmt, decimal CreditMemoAmt, decimal SalesAmt);

/// <summary>
/// The daily report: the date it used, the day's documents by type and number (the screen), and for the printed report the sales per
/// customer and the receipts (SD-BR-810).
/// </summary>
public sealed record DailyReportDto(
    DateOnly CurDt, IReadOnlyList<DailyReportRowDto> Rows, IReadOnlyList<DailyReportSalesDto> Sales, IReadOnlyList<DailyReportRowDto> Receipts);
