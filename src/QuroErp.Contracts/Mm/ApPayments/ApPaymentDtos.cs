namespace QuroErp.Contracts.Mm.ApPayments;

/// <summary>AP payment API routes (MM-UC-020).</summary>
public static class ApPaymentRoutes
{
    /// <summary>GET list (query <see cref="ApPaymentSearchQuery"/>), POST new payment; GET, PUT, DELETE {Base}/{id}.</summary>
    public const string Base = "api/mm/ap-payments";

    /// <summary>
    /// GET {Base}/open-invoices?vendorId&amp;currencyCode&amp;excludePaymentId: supplier invoices and Debit Memos to pay (MM-BR-961).
    /// </summary>
    public const string OpenInvoices = "open-invoices";

    /// <summary>Most rows the list returns, newest first.</summary>
    public const int MaxListSize = 200;
}

/// <summary>List and find conditions; all optional. ClsApNo matches the start of the number.</summary>
public sealed record ApPaymentSearchQuery(string? ClsApNo, long? VendorId, DateOnly? FromDt, DateOnly? ToDt);

public sealed record ApPaymentSummaryDto(
    long Id, string ClsApNo, DateOnly ClsDt, long? VendorId, string? VendorName, string PayMethod, string CurrencyCode, decimal PayAmt,
    decimal TotalAmt);

/// <summary>
/// One payment. TotalAmt is the sum of the line amounts, computed by the server (MM-BR-957); UnappliedAmt = PayAmt − TotalAmt
/// (MM-BR-958).
/// </summary>
/// <param name="ClsApNo">CP + yymm of the payment date + 6 digits (MM-BR-951).</param>
/// <param name="PayMethod">An AP_PAYMENT_METHOD code (MM-BR-952).</param>
public sealed record ApPaymentDto(
    long Id,
    string ClsApNo,
    long? VendorId,
    string? VendorName,
    DateOnly ClsDt,
    string PayMethod,
    string CurrencyCode,
    decimal ExchangeRate,
    string? RefNo,
    decimal PayAmt,
    decimal TotalAmt,
    decimal UnappliedAmt,
    string? Remarks,
    IReadOnlyList<ApPaymentLineDto> Lines,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt = null,
    string? CreatedBy = null,
    string? UpdatedBy = null);

/// <summary>
/// One payment line and the invoice it pays. ClsAmt is negative for a Debit Memo (MM-BR-954); BalAmt is the invoice's balance
/// now. FxDiffBaseAmt is the exchange difference in base currency (MM-BR-965).
/// </summary>
/// <param name="Type">INV, or DM for a Debit Memo.</param>
/// <param name="RefNo">The vendor's invoice number.</param>
public sealed record ApPaymentLineDto(
    long Id,
    int Seq,
    long SupplierInvoiceId,
    string InvoiceNo,
    string Type,
    DateOnly InvoiceDt,
    DateOnly DueDt,
    string RefNo,
    decimal TotAmt,
    decimal BalAmt,
    decimal ClsAmt,
    decimal FxDiffBaseAmt);

/// <summary>
/// New or changed payment. The vendor cannot change once saved (422 MM-E-966). CurrencyCode null takes the saved currency, or the
/// vendor's for a new payment (the base currency when the vendor has none); ExchangeRate null takes the payment date's rate.
/// The currency cannot change while lines are saved (422 MM-E-964).
/// </summary>
/// <param name="Lines">Every line to keep, unchanged and with its Id, and the new lines without an Id. A saved line left out is
/// deleted and gives its amount back to the invoice; a changed saved line is refused (MM-BR-956).</param>
/// <param name="UpdatedAt">Required on PUT: the value from the last GET (409 when it differs).</param>
public sealed record SaveApPaymentRequest(
    long VendorId,
    DateOnly ClsDt,
    string? PayMethod,
    string? CurrencyCode,
    decimal? ExchangeRate,
    string? RefNo,
    decimal PayAmt,
    string? Remarks,
    IReadOnlyList<SaveApPaymentLineRequest> Lines,
    DateTimeOffset? UpdatedAt);

/// <param name="ClsAmt">Not 0, with the sign of the invoice balance: negative for a Debit Memo (MM-BR-954).</param>
public sealed record SaveApPaymentLineRequest(long? Id, long SupplierInvoiceId, decimal ClsAmt);

/// <summary>
/// A supplier invoice or Debit Memo the payment can clear (MM-BR-961): of the vendor, in the currency, not void, with a balance.
/// BalAmt is the default line amount.
/// </summary>
public sealed record OpenSupplierInvoiceDto(
    long SupplierInvoiceId,
    string InvoiceNo,
    string Type,
    DateOnly InvoiceDt,
    DateOnly DueDt,
    string RefNo,
    string CurrencyCode,
    decimal ExchangeRate,
    decimal TotAmt,
    decimal BalAmt);
