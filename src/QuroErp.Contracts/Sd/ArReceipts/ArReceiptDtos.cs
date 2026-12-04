namespace QuroErp.Contracts.Sd.ArReceipts;

/// <summary>AR receipt API routes (SD-UC-029).</summary>
public static class ArReceiptRoutes
{
    /// <summary>GET list (query <see cref="ArReceiptSearchQuery"/>), POST new receipt; GET, PUT, DELETE {Base}/{id}.</summary>
    public const string Base = "api/sd/ar-receipts";

    /// <summary>GET {Base}/open-invoices?customerId&amp;currencyCode&amp;excludeReceiptId: sales invoices to receive (SD-BR-711).</summary>
    public const string OpenInvoices = "open-invoices";

    /// <summary>Most rows the list returns, newest first.</summary>
    public const int MaxListSize = 200;
}

/// <summary>List and find conditions; all optional. ClsArNo matches the start of the number.</summary>
public sealed record ArReceiptSearchQuery(string? ClsArNo, long? CustomerId, DateOnly? FromDt, DateOnly? ToDt);

public sealed record ArReceiptSummaryDto(
    long Id, string ClsArNo, DateOnly ClsDt, long? CustomerId, string? CustomerName, string PayMethod, string CurrencyCode,
    decimal ReceiveAmt, decimal TotalAmt);

/// <summary>
/// One receipt. TotalAmt is the sum of the line amounts and DcAmt the sum of the line discounts, computed by the server
/// (SD-BR-707); UnappliedAmt = ReceiveAmt − TotalAmt (SD-BR-708).
/// </summary>
/// <param name="ClsArNo">CR + yymm of the receipt date + 6 digits (SD-BR-701).</param>
/// <param name="PayMethod">An AR_PAYMENT_METHOD code (SD-BR-702).</param>
public sealed record ArReceiptDto(
    long Id,
    string ClsArNo,
    long? CustomerId,
    string? CustomerName,
    DateOnly ClsDt,
    string PayMethod,
    string CurrencyCode,
    decimal ExchangeRate,
    string? RefNo,
    decimal ReceiveAmt,
    decimal TotalAmt,
    decimal DcAmt,
    decimal UnappliedAmt,
    string? Remarks,
    IReadOnlyList<ArReceiptLineDto> Lines,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt = null,
    string? CreatedBy = null,
    string? UpdatedBy = null);

/// <summary>
/// One receipt line and the invoice it clears. BalAmt is the invoice's balance now; CreditAmt is the sum of the Credit Memos
/// applied to the invoice (read only, SD-BR-260). FxDiffBaseAmt is the exchange difference in base currency (SD-BR-722).
/// </summary>
public sealed record ArReceiptLineDto(
    long Id,
    int Seq,
    long SalesInvoiceId,
    string DnNo,
    DateOnly? DnDt,
    DateOnly? DueDt,
    decimal TotDnAmt,
    decimal BalAmt,
    decimal ClsAmt,
    decimal CreditAmt,
    decimal DcAmt,
    decimal FxDiffBaseAmt);

/// <summary>
/// New or changed receipt. The customer cannot change once saved (422 SD-E-714). CurrencyCode null takes the saved currency, or
/// the customer's for a new receipt (the base currency when the customer has none); ExchangeRate null takes the receipt date's
/// rate. The currency cannot change while lines are saved (422 SD-E-721).
/// </summary>
/// <param name="Lines">Every line to keep, unchanged and with its Id, and the new lines without an Id. A saved line left out is
/// deleted and gives its amount back to the invoice; a changed saved line is refused (SD-BR-706).</param>
/// <param name="UpdatedAt">Required on PUT: the value from the last GET (409 when it differs).</param>
public sealed record SaveArReceiptRequest(
    long CustomerId,
    DateOnly ClsDt,
    string? PayMethod,
    string? CurrencyCode,
    decimal? ExchangeRate,
    string? RefNo,
    decimal ReceiveAmt,
    string? Remarks,
    IReadOnlyList<SaveArReceiptLineRequest> Lines,
    DateTimeOffset? UpdatedAt);

/// <param name="ClsAmt">0 or more (SD-BR-704).</param>
/// <param name="DcAmt">Discount, 0 or more; ClsAmt + DcAmt is above 0 and not above the invoice balance (SD-BR-704, SD-BR-705).</param>
public sealed record SaveArReceiptLineRequest(long? Id, long SalesInvoiceId, decimal ClsAmt, decimal DcAmt);

/// <summary>
/// A sales invoice the receipt can clear (SD-BR-711): of the customer, in the currency, not void, not a Credit Memo, with a
/// balance. BalAmt is the default line amount; CreditAmt is the sum of the Credit Memos applied to it.
/// </summary>
public sealed record OpenSalesInvoiceDto(
    long SalesInvoiceId,
    string DnNo,
    DateOnly? DnDt,
    DateOnly? DueDt,
    string CurrencyCode,
    decimal ExchangeRate,
    decimal TotDnAmt,
    decimal BalAmt,
    decimal CreditAmt);
