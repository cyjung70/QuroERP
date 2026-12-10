namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Customer payment list routes (SD-UC-037).</summary>
public static class CustomerPaymentRoutes
{
    public const string Lines = "api/sd/reports/customer-payment";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// Customer payment list conditions (SD-BR-806). FromDt and ToDt are the receipt date period, both included: without them this
/// month in the company time zone. CName is the start of the customer name, upper case.
/// </summary>
public sealed class CustomerPaymentQuery
{
    public DateOnly? FromDt { get; init; }

    public DateOnly? ToDt { get; init; }

    public string? CName { get; init; }
}

/// <summary>
/// An AR receipt of the period (SD-BR-806). PayMethod and RefNo are separate columns. TotalAmt is the receipt header total (the
/// lines' applied amounts, SD-BR-707) in the receipt's currency.
/// </summary>
public sealed record CustomerPaymentRowDto(
    long ArReceiptId, long? CustomerId, string CName, string ClsArNo, DateOnly ClsDt, string PayMethod, string? RefNo, string? Remarks,
    string CurrencyCode, decimal TotalAmt);

/// <summary>The receipts' total of a currency.</summary>
public sealed record CustomerPaymentTotalDto(string CurrencyCode, decimal TotalAmt);

/// <summary>The report: the period it used, the receipts by customer and receipt number, and a total per currency (SD-BR-806).</summary>
public sealed record CustomerPaymentReportDto(
    DateOnly FromDt, DateOnly ToDt, IReadOnlyList<CustomerPaymentRowDto> Rows, IReadOnlyList<CustomerPaymentTotalDto> CurrencyTotals);
