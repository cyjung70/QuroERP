namespace QuroErp.Contracts.Sd.CreditApplications;

/// <summary>Credit Memo application API routes (SD-UC-030, SD-UC-031).</summary>
public static class CreditApplicationRoutes
{
    /// <summary>GET and PUT {Base}?applyFlag=I|C (I when left out), where {id} is the sales invoice.</summary>
    public const string Base = "api/sd/sales-invoices/{id:long}/credit-applications";

    /// <summary>The route of one invoice.</summary>
    public static string Of(long salesInvoiceId) => $"api/sd/sales-invoices/{salesInvoiceId}/credit-applications";

    /// <summary>GET {History}?salesInvoiceIds=1,2: the applications of the receipt lines' invoices by every path (SD-BR-260).</summary>
    public const string History = "api/sd/credit-applications";
}

/// <summary>
/// The application window of one invoice and path (SD-BR-259). Amounts are positive. PaidAmt is what receipts took off the
/// invoice (amount and discount), AppliedAmt what Credit Memos took off by every path, and TotalAmt what this path's application
/// took off (SD-BR-256). ClsDt is the date of this path's last application (SD-BR-257), null when there is none. UpdatedAt is the
/// invoice's, which the PUT sends back. AvailableCredit is the credit the customer's Credit Memos have left in every currency
/// (SD-BR-118), which the receipt screen shows again after a save (SD-BR-260).
/// </summary>
/// <param name="ApplyFlag">I from the invoice screen, C from the receipt screen.</param>
/// <param name="CreditMemos">The customer's Credit Memos in the invoice currency that are not void and have credit left (SD-BR-259).</param>
/// <param name="Lines">This path's saved lines in the order they were applied.</param>
public sealed record CreditApplicationDto(
    long SalesInvoiceId,
    string DnNo,
    string Status,
    long CustomerId,
    string? CustomerName,
    string CurrencyCode,
    string ApplyFlag,
    decimal TotDnAmt,
    decimal PaidAmt,
    decimal AppliedAmt,
    decimal TotalAmt,
    decimal BalAmt,
    DateOnly? ClsDt,
    IReadOnlyList<AvailableCreditMemoDto> CreditMemos,
    IReadOnlyList<CreditApplicationLineDto> Lines,
    DateTimeOffset UpdatedAt,
    decimal AvailableCredit);

/// <summary>A Credit Memo the invoice can take credit from. TotDnAmt is its total and CreditAmt the credit left, both positive.</summary>
public sealed record AvailableCreditMemoDto(long CreditMemoId, string DnNo, DateOnly? DnDt, decimal TotDnAmt, decimal CreditAmt);

/// <summary>
/// A saved application line. CreditAmt is the credit the Credit Memo had left when it was applied and RemainingAmt = CreditAmt −
/// ClsAmt (SD-BR-258). FxDiffBaseAmt is the exchange difference in base currency (BC-BR-414).
/// </summary>
public sealed record CreditApplicationLineDto(
    long Id,
    long CreditMemoId,
    string CmNo,
    DateOnly? CmDt,
    DateOnly ClsDt,
    decimal TotDnAmt,
    decimal CreditAmt,
    decimal ClsAmt,
    decimal RemainingAmt,
    decimal FxDiffBaseAmt);

/// <summary>
/// A saved application line of an invoice by either path (SD-BR-260), for the receipt window's history grid. ApplyFlag is I (invoice
/// screen) or C (receipt screen); CreditAmt is the credit the Credit Memo had left before the line and RemainingAmt = CreditAmt −
/// ClsAmt (SD-BR-258). Rows come by invoice number, then apply date and line id.
/// </summary>
public sealed record CreditApplicationHistoryDto(
    long Id,
    long SalesInvoiceId,
    string DnNo,
    string ApplyFlag,
    DateOnly ClsDt,
    long CreditMemoId,
    string CmNo,
    DateOnly? CmDt,
    decimal CreditAmt,
    decimal ClsAmt,
    decimal RemainingAmt);

/// <summary>
/// The application to save. New lines are dated ClsDt (required when there is one).
/// </summary>
/// <param name="Lines">Every saved line to keep, unchanged and with its Id, and the new lines without an Id. A saved line left out
/// is deleted and gives its amount back to both documents; a changed saved line is refused (422 SD-E-255).</param>
/// <param name="UpdatedAt">Required: the invoice's value from the last GET (409 when it differs).</param>
public sealed record SaveCreditApplicationRequest(DateOnly ClsDt, IReadOnlyList<SaveCreditApplicationLineRequest> Lines, DateTimeOffset? UpdatedAt);

/// <param name="ClsAmt">Above 0, not above the Credit Memo's credit left or the invoice balance (SD-BR-252).</param>
public sealed record SaveCreditApplicationLineRequest(long? Id, long CreditMemoId, decimal ClsAmt);
