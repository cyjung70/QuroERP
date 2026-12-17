namespace QuroErp.Contracts.Sd.CreditMemos;

/// <summary>Credit Memo API routes (SD-UC-004).</summary>
public static class CreditMemoRoutes
{
    /// <summary>GET list (query <see cref="CreditMemoSearchQuery"/>), POST new Credit Memo; GET, PUT, DELETE {Base}/{id}.</summary>
    public const string Base = "api/sd/credit-memos";

    /// <summary>GET {Base}/{id}/print/credit-memo.pdf.</summary>
    public const string PrintCreditMemo = "print/credit-memo.pdf";

    /// <summary>GET {Base}/{id}/print/tax-invoice.pdf: the KR amended tax invoice (SD-BR-232).</summary>
    public const string PrintTaxInvoice = "print/tax-invoice.pdf";

    /// <summary>Most rows the list returns, newest first.</summary>
    public const int MaxListSize = 200;
}

/// <summary>
/// List conditions; all optional. DnNo matches the start of the number; CustomerName matches part of the customer's name, ignoring
/// case.
/// </summary>
public sealed record CreditMemoSearchQuery(string? DnNo, long? CustomerId, DateOnly? FromDt, DateOnly? ToDt, string? CustomerName = null);

/// <summary>A row of the find dialog. Amounts are positive (SD-BR-201).</summary>
public sealed record CreditMemoSummaryDto(
    long Id, string DnNo, string Status, DateOnly DnDt, long CustomerId, string? CustomerName, string CurrencyCode, decimal TotDnAmt,
    decimal BalAmt);

/// <summary>
/// One Credit Memo. Quantities and amounts are positive as the screen shows them; they are stored negative (SD-BR-201). Status is
/// OP, PA, CL or VO (SD-BR-204). Addr1 to ZipCode are the customer's address, read only. Reasons are the eight reason checks in order
/// (SD-BR-208). Applied is true once part of it is applied to an invoice (total ≠ balance); MadeByDocument when a sales return or an
/// unshipped cancellation made it (SD-BR-203). Both lock it. OriginalDnNo is the invoice such a document came from. Restocked is
/// true for a migrated Credit Memo that took stock back; it is read only (SD-BR-214). TaxIncluded: prices and amounts include VAT
/// (BC-BR-549); one a document made has its original invoice's (BC-BR-553).
/// </summary>
public sealed record CreditMemoDto(
    long Id,
    string DnNo,
    string Status,
    long CustomerId,
    string? CustomerName,
    string? Addr1,
    string? Addr2,
    string? City,
    string? State,
    string? Country,
    string? ZipCode,
    DateOnly DnDt,
    string CurrencyCode,
    decimal ExchangeRate,
    string? Rep,
    string? Remarks,
    IReadOnlyList<bool> Reasons,
    decimal SupplyAmt,
    decimal TaxAmt,
    decimal TotDnAmt,
    decimal TotBaseAmt,
    decimal BalAmt,
    bool Applied,
    bool MadeByDocument,
    string? OriginalDnNo,
    IReadOnlyList<CreditMemoLineDto> Lines,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt = null,
    string? CreatedBy = null,
    string? UpdatedBy = null,
    bool Restocked = false,
    bool TaxIncluded = false);

/// <summary>One line, positive (SD-BR-201). StdPrc is the item's standard sales price.</summary>
public sealed record CreditMemoLineDto(
    long Id,
    int Seq,
    long ItemId,
    string? ItemCd,
    string? ItemName,
    string? Unit,
    decimal DnQty,
    decimal DnPrc,
    decimal DnAmt,
    decimal? StdPrc,
    long TaxCodeId,
    decimal SupplyAmt,
    decimal TaxAmt);

/// <summary>
/// New or changed Credit Memo. Lines are the whole list: saved lines come back with their Id and may change qty, price and tax code
/// (SD-BR-211); saved lines left out are deleted. The currency is the customer's (SD-BR-231); ExchangeRate null takes the rate of
/// the Credit Memo date (BC-BR-412). Rep null takes the customer's on a new Credit Memo. Reasons are up to eight checks (SD-BR-208).
/// UpdatedAt is required on PUT. TaxIncluded (VAT included, BC-BR-549): null keeps the saved value; a new Credit Memo without an
/// original document takes the customer's, then the company default (BC-BR-550, BC-BR-553). True in a US company is 400 BC-E-549.
/// </summary>
public sealed record SaveCreditMemoRequest(
    long CustomerId,
    DateOnly DnDt,
    string? Rep,
    string? Remarks,
    IReadOnlyList<bool>? Reasons,
    IReadOnlyList<SaveCreditMemoLineRequest> Lines,
    DateTimeOffset? UpdatedAt,
    decimal? ExchangeRate = null,
    bool? TaxIncluded = null)
{
    /// <summary>
    /// Not enterable: the server calculates the tax amount from the tax code and amounts, so any value here is refused with 400
    /// BC-E-545 and nothing is saved (BC-BR-545). Leave it out.
    /// </summary>
    public decimal? TaxAmt { get; init; }
}

/// <summary>A line: qty above 0 (SD-BR-201), price not 0 (SD-BR-202). TaxCodeId null takes the item's default.</summary>
public sealed record SaveCreditMemoLineRequest(long? Id, long ItemId, string? ItemName, decimal DnQty, decimal DnPrc, long? TaxCodeId)
{
    /// <summary>
    /// Not enterable: the server calculates the tax amount from the tax code and amounts, so any value here is refused with 400
    /// BC-E-545 and nothing is saved (BC-BR-545). Leave it out.
    /// </summary>
    public decimal? TaxAmt { get; init; }
}
