namespace QuroErp.Contracts.Sd.Quotations;

/// <summary>Quotation API routes (SD-UC-053).</summary>
public static class QuotationRoutes
{
    /// <summary>GET list (query <see cref="QuotationSearchQuery"/>), POST new quotation; GET, PUT, DELETE {Base}/{id}.</summary>
    public const string Base = "api/sd/quotations";

    /// <summary>POST {Base}/{id}/lost with <see cref="MarkQuotationLostRequest"/> (SD-BR-655).</summary>
    public const string Lost = "lost";

    /// <summary>POST {Base}/{id}/reopen with <see cref="ReopenQuotationRequest"/> (SD-BR-655).</summary>
    public const string Reopen = "reopen";

    /// <summary>GET {Base}/{id}/print.pdf: the quotation form (SD-BR-659).</summary>
    public const string Print = "print.pdf";

    /// <summary>Most rows the list returns, newest first.</summary>
    public const int MaxListSize = 200;
}

/// <summary>
/// List conditions, all optional. QuotationNo matches the start of the number. Status is a visible status (OP, CV, LO, EX,
/// SD-BR-654). FromDt and ToDt bound the quotation date.
/// </summary>
public sealed record QuotationSearchQuery(string? QuotationNo, long? CustomerId, string? Status, DateOnly? FromDt, DateOnly? ToDt);

/// <summary>A quotation of the list with its visible status (SD-BR-654).</summary>
public sealed record QuotationSummaryDto(
    long Id, string QuotationNo, string Status, DateOnly QuotationDt, DateOnly ValidTo, long CustomerId, string? CustomerName, string CurrencyCode,
    decimal TotAmt);

/// <summary>
/// One quotation. Status is the visible status (SD-BR-654): OP, CV (every line converted), LO (lost) or EX (OP past valid_to).
/// Amounts are computed by the server as on a sales order (SD-BR-651): SupplyAmt + TaxAmt = TotAmt, TotBaseAmt in base currency.
/// HasConvertedLines locks the customer and currency (SD-BR-656). TaxIncluded: prices
/// and line amounts include VAT, so the supply amount is computed back (BC-BR-544, BC-BR-549); always false in a US company.
/// </summary>
public sealed record QuotationDto(
    long Id,
    string QuotationNo,
    string Status,
    long CustomerId,
    string? CustomerName,
    DateOnly QuotationDt,
    DateOnly ValidTo,
    string CurrencyCode,
    decimal ExchangeRate,
    bool TaxIncluded,
    string? LostReason,
    string? ShipName,
    string? ShipAddr1,
    string? ShipAddr2,
    string? ShipCity,
    string? ShipState,
    string? ShipZipCode,
    string? ShipCountry,
    string? ShipPhone,
    string? Remarks,
    string? DcStatus,
    decimal SupplyAmt,
    decimal TaxAmt,
    decimal TotAmt,
    decimal TotBaseAmt,
    bool HasConvertedLines,
    IReadOnlyList<QuotationLineDto> Lines,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt = null,
    string? CreatedBy = null,
    string? UpdatedBy = null);

/// <summary>
/// One line. Amt = Qty × Prc × (1 + DcRate / 100) as on a sales order (SD-BR-005, SD-BR-651). ConvertedQty is the quantity sales
/// orders took (SD-BR-658); RemainingQty = Qty − ConvertedQty.
/// </summary>
public sealed record QuotationLineDto(
    long Id,
    int Seq,
    long ItemId,
    string? ItemCd,
    string? ItemName,
    string? Unit,
    decimal Qty,
    decimal Prc,
    decimal Amt,
    string? DcCd,
    decimal DcRate,
    decimal? StdPrc,
    long TaxCodeId,
    decimal SupplyAmt,
    decimal TaxAmt,
    decimal ConvertedQty,
    decimal RemainingQty);

/// <summary>
/// New or changed quotation. Lines are the whole list in screen order: lines left out are deleted, lines without Id are added.
/// Empty values default from the customer: CurrencyCode (trade currency, then base currency), the ship-to (when every ship-to
/// field is empty). ExchangeRate defaults to the latest rate (BC-BR-412); ValidTo to QuotationDt + 30 days (SD-BR-653).
/// UpdatedAt is required on PUT. TaxIncluded (VAT included, BC-BR-549~551): null keeps the saved value, and a new quotation takes the
/// customer's, then the company default (BC-BR-550); a change recalculates supply and tax with the prices as they are. True in a US
/// company is 400 BC-E-549.
/// </summary>
public sealed record SaveQuotationRequest(
    long CustomerId,
    DateOnly QuotationDt,
    DateOnly? ValidTo,
    string? CurrencyCode,
    decimal? ExchangeRate,
    string? ShipName,
    string? ShipAddr1,
    string? ShipAddr2,
    string? ShipCity,
    string? ShipState,
    string? ShipZipCode,
    string? ShipCountry,
    string? ShipPhone,
    string? Remarks,
    IReadOnlyList<SaveQuotationLineRequest> Lines,
    DateTimeOffset? UpdatedAt,
    bool? TaxIncluded = null)
{
    /// <summary>
    /// Not enterable: the server calculates the tax amount from the tax code and amounts, so any value here is refused with 400
    /// BC-E-545 and nothing is saved (BC-BR-545). Leave it out.
    /// </summary>
    public decimal? TaxAmt { get; init; }
}

/// <summary>
/// One line. Qty defaults to 1, Prc to the customer's price (SD-BR-401), TaxCodeId to the line tax default (SD-BR-033). DcCd null
/// on a new line takes the customer's discount status (SD-BR-405); an empty string means no discount.
/// </summary>
public sealed record SaveQuotationLineRequest(long? Id, long ItemId, string? ItemName, decimal? Qty, decimal? Prc, string? DcCd, long? TaxCodeId)
{
    /// <summary>
    /// Not enterable: the server calculates the tax amount from the tax code and amounts, so any value here is refused with 400
    /// BC-E-545 and nothing is saved (BC-BR-545). Leave it out.
    /// </summary>
    public decimal? TaxAmt { get; init; }
}

/// <summary>Marks an OP quotation lost with the reason (SD-BR-655).</summary>
public sealed record MarkQuotationLostRequest(string? Reason, DateTimeOffset UpdatedAt);

/// <summary>Takes a lost quotation back to OP (SD-BR-655).</summary>
public sealed record ReopenQuotationRequest(DateTimeOffset UpdatedAt);
