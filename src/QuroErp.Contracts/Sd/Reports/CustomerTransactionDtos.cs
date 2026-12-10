namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Customer transaction report routes (SD-UC-040).</summary>
public static class CustomerTransactionRoutes
{
    public const string Base = "api/sd/reports/customer-transactions";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// Customer transaction conditions (SD-BR-808). CustomerId is required (400 Common-E-005 without it, 404 Common-E-006 when the
/// company has no such customer). From and To are the document date period, both days included: without dates the last 120 days
/// up to today in the company time zone; a missing From is 120 days before To, a missing To is today.
/// </summary>
public sealed class CustomerTransactionQuery
{
    public long? CustomerId { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }
}

/// <summary>
/// A document of the customer (SD-BR-808). TransType is SO (sales order), IV (invoice), CM (Credit Memo, negative) or CR
/// (receipt). DocumentId is the id of the document's own table, TransNo its number. Amounts are in the document currency and null
/// where the type has none: SoAmt for a sales order; InvoiceAmt and BalAmt (current balance) for an invoice or Credit Memo, 0 for a
/// void invoice; PaymentAmt (applied total), ApplyCreditAmt (Credit applied from the receipt screen) and DcAmt (discount) for a
/// receipt.
/// </summary>
public sealed record CustomerTransactionRowDto(
    string TransType,
    long DocumentId,
    string TransNo,
    DateOnly TransDt,
    string CurrencyCode,
    decimal? SoAmt,
    decimal? InvoiceAmt,
    decimal? PaymentAmt,
    decimal? BalAmt,
    decimal? ApplyCreditAmt,
    decimal? DcAmt);

/// <summary>The report: the customer, the period it used and the documents by date, oldest first (SD-BR-808).</summary>
public sealed record CustomerTransactionReportDto(
    long CustomerId, string CName, DateOnly From, DateOnly To, IReadOnlyList<CustomerTransactionRowDto> Rows);
