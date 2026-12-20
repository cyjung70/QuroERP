namespace QuroErp.Contracts.Sd.SalesOrders;

/// <summary>Sales order API routes (SD-UC-002).</summary>
public static class SalesOrderRoutes
{
    /// <summary>GET list (query <see cref="SalesOrderSearchQuery"/>), POST new order; GET, PUT, DELETE {Base}/{id}.</summary>
    public const string Base = "api/sd/sales-orders";

    /// <summary>GET {Base}/line-defaults with <see cref="SalesOrderLineDefaultsQuery"/>: the values of a new line (SD-BR-016, 033, 401, 405).</summary>
    public const string LineDefaults = "line-defaults";

    /// <summary>POST {Base}/line-file with a multipart "file" and <see cref="SalesOrderLineFileQuery"/>: lines of a line or barcode file (SD-BR-017~022).</summary>
    public const string LineFile = "line-file";

    /// <summary>
    /// POST {Base}/barcode-uploads with a multipart "file" and <see cref="SalesOrderBarcodeUploadQuery"/>: lines of a barcode file
    /// (SD-UC-045, SD-BR-022). Same result as <see cref="LineFile"/> with kind BARCODE.
    /// </summary>
    public const string BarcodeUploads = "barcode-uploads";

    /// <summary>
    /// POST {Base}/line-uploads with a multipart "file" and <see cref="SalesOrderLineUploadQuery"/>: line candidates of an
    /// "item code,qty" file with their price and amount (SD-UC-044, SD-BR-017~021).
    /// </summary>
    public const string LineUploads = "line-uploads";

    /// <summary>GET {Base}/discount-rates: the discount codes a line can take, with their rates (SD-BR-404).</summary>
    public const string DiscountRates = "discount-rates";

    /// <summary>
    /// GET {Base}/open-quotation-lines with <see cref="SalesOrderOpenQuotationLinesQuery"/>: quotation lines the order can take
    /// (SD-BR-657).
    /// </summary>
    public const string OpenQuotationLines = "open-quotation-lines";

    /// <summary>
    /// GET {Base}/cart-lines with <see cref="SalesOrderCartLinesQuery"/>: the signed-in user's cart lines as new order lines
    /// (SD-UC-002 basic flow 4, SD-BR-601). The picked lines go back in the save request as <see cref="SaveSalesOrderLineRequest.CartItemId"/>.
    /// </summary>
    public const string CartLines = "cart-lines";

    /// <summary>Multipart field of the line file.</summary>
    public const string LineFileFormField = "file";

    /// <summary>GET {Base}/{id}/print/... PDFs (print-documents.md).</summary>
    public const string PrintSalesOrder = "print/sales-order.pdf";
    public const string PrintPickingList = "print/picking-list.pdf";
    public const string PrintSetComponentList = "print/set-component-list.pdf";

    /// <summary>Most rows the list returns, newest first.</summary>
    public const int MaxListSize = 200;
}

/// <summary>Line file kinds (SD-BR-017, SD-BR-022).</summary>
public static class SalesOrderLineFileKind
{
    /// <summary>"item code,qty" per line.</summary>
    public const string Item = "ITEM";

    /// <summary>"barcode,qty" per line; the barcode is bc_item.upc_code.</summary>
    public const string Barcode = "BARCODE";
}

/// <summary>List and find conditions; all optional. SoNo matches the start of the number, CustomerName any part of the name.</summary>
public sealed record SalesOrderSearchQuery(
    string? SoNo, long? CustomerId, string? Status, DateOnly? FromDt, DateOnly? ToDt, string? CustomerName = null);

public sealed record SalesOrderSummaryDto(
    long Id, string SoNo, string Status, DateOnly SoDt, long CustomerId, string? CustomerName, string CurrencyCode, decimal TotSoAmt, string ConfirmStatus = "CF");

/// <summary>
/// One sales order. Amounts are computed by the server: SupplyAmt + TaxAmt = TotSoAmt (SD-BR-007, SD-BR-034), TotBaseAmt in base
/// currency; TaxAmt is an estimate (BC-BR-547). DcStatus is the customer's discount status, shown only. BillingFlowLocked is true
/// when a shipment or invoice exists, so the billing flow cannot change (SD-BR-035). Status is set by shipments (SD-BR-012).
/// CreatedAt, CreatedBy and UpdatedBy are the audit line of the screen; migrated rows may lack them. TaxIncluded: prices and line
/// amounts include VAT, so the supply amount is computed back (BC-BR-544, BC-BR-549); always false in a US company.
/// </summary>
public sealed record SalesOrderDto(
    long Id,
    string SoNo,
    string Status,
    long CustomerId,
    string? CustomerName,
    DateOnly SoDt,
    DateOnly? ExpShipDt,
    DateOnly? DueDt,
    string CurrencyCode,
    decimal ExchangeRate,
    string BillingFlow,
    bool BillingFlowLocked,
    string? Rep,
    string? Terms,
    string? ShipVia,
    string? FreightCharge,
    string? ShipName,
    string? ShipAddr1,
    string? ShipAddr2,
    string? ShipCity,
    string? ShipState,
    string? ShipZipCode,
    string? ShipCountry,
    string? ShipPhone,
    string? ShipFax,
    string? Remarks,
    string? DcStatus,
    decimal SupplyAmt,
    decimal TaxAmt,
    decimal TotSoAmt,
    decimal TotBaseAmt,
    IReadOnlyList<SalesOrderLineDto> Lines,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt = null,
    string? CreatedBy = null,
    string? UpdatedBy = null,
    bool TaxIncluded = false,
    string ConfirmStatus = "CF",
    bool CanUnconfirm = false);

/// <summary>
/// One line. SoAmt = SoQty × SoPrc × (1 + DcRate / 100) (SD-BR-005); DcRate is a negative percentage from the discount code
/// (SD-BR-404). StdPrc is the item's standard sales price. ShipQty is shipped (SD-BR-012) and DnQty invoiced; InvNo is the
/// latest invoice of the line.
/// </summary>
public sealed record SalesOrderLineDto(
    long Id,
    int Seq,
    long ItemId,
    string? ItemCd,
    string? ItemName,
    decimal SoQty,
    decimal SoPrc,
    decimal SoAmt,
    string? DcCd,
    decimal DcRate,
    decimal? StdPrc,
    long TaxCodeId,
    decimal SupplyAmt,
    decimal TaxAmt,
    decimal ShipQty,
    decimal DnQty,
    string? InvNo,
    string? Unit = null,
    long? QuotationLineId = null);

/// <summary>
/// New or changed sales order. Lines are the whole list in screen order: lines left out are deleted, lines without Id are added.
/// Empty values default from the customer: Rep, Terms, FreightCharge, the ship-to (when every ship-to field is empty),
/// CurrencyCode (trade currency, then base currency, SD-BR-031), BillingFlow (SD-BR-035). ExchangeRate defaults to the latest
/// rate (BC-BR-412); ExpShipDt to SoDt; DueDt to the terms (SD-BR-008). UpdatedAt is required on PUT. The answers:
/// UpdateCustomerShipTo (SD-BR-009, 422 SD-W-009), UpdatePriceLevel (SD-BR-010, 422 SD-W-010) and ConfirmCreditLimit (SD-BR-309,
/// 422 SD-W-309). Null asks with 422 and confirmField; true goes on (and for the first two also updates the customer or price
/// level); false goes on without the update. TaxIncluded (VAT included, BC-BR-549~551): null keeps the saved value, and a new order
/// takes the customer's, then the company default (BC-BR-550); a change recalculates supply and tax with the prices as they are.
/// True in a US company is 400 BC-E-549.
/// </summary>
public sealed record SaveSalesOrderRequest(
    long CustomerId,
    DateOnly SoDt,
    DateOnly? ExpShipDt,
    DateOnly? DueDt,
    string? CurrencyCode,
    decimal? ExchangeRate,
    string? BillingFlow,
    string? Rep,
    string? Terms,
    string? ShipVia,
    string? FreightCharge,
    string? ShipName,
    string? ShipAddr1,
    string? ShipAddr2,
    string? ShipCity,
    string? ShipState,
    string? ShipZipCode,
    string? ShipCountry,
    string? ShipPhone,
    string? ShipFax,
    string? Remarks,
    IReadOnlyList<SaveSalesOrderLineRequest> Lines,
    DateTimeOffset? UpdatedAt,
    bool? UpdateCustomerShipTo = null,
    bool? UpdatePriceLevel = null,
    bool? ConfirmCreditLimit = null,
    bool? TaxIncluded = null)
{
    /// <summary>
    /// True saves a draft (document-state.md 2, BC-BR-601): no stock, balance or posting event, only lengths, decimals and code
    /// values are checked (BC-BR-604), and the next document cannot pick it until it is confirmed (BC-BR-603). The screen never
    /// sends it: null or false saves a confirmed document as before. Only a new document takes it; a change keeps the saved status.
    /// </summary>
    public bool? Draft { get; init; }

    /// <summary>
    /// Not enterable: the server calculates the tax amount from the tax code and amounts, so any value here is refused with 400
    /// BC-E-545 and nothing is saved (BC-BR-545). Leave it out.
    /// </summary>
    public decimal? TaxAmt { get; init; }
}

/// <summary>
/// One line. SoQty defaults to 1 (SD-BR-016), SoPrc to the customer's price (SD-BR-401), TaxCodeId to the line tax default
/// (SD-BR-033). DcCd null on a new line takes the customer's discount status (SD-BR-405); an empty string means no discount.
/// QuotationLineId on a new line takes that quotation line (SD-BR-657): the line gets the quotation line's price, discount code and
/// rate and tax code, and the quotation line's converted quantity grows (SD-BR-658). A saved line keeps the link it was saved with.
/// CartItemId on a new line is the cart line it was imported from (<see cref="SalesOrderCartLineDto.CartItemId"/>): the save
/// deletes that cart line of the signed-in user in the same transaction (SD-BR-011). It is not stored on the order line and is
/// ignored on a saved line.
/// </summary>
public sealed record SaveSalesOrderLineRequest(
    long? Id, long ItemId, string? ItemName, decimal? SoQty, decimal? SoPrc, string? DcCd, long? TaxCodeId, long? QuotationLineId = null,
    long? CartItemId = null)
{
    /// <summary>
    /// Not enterable: the server calculates the tax amount from the tax code and amounts, so any value here is refused with 400
    /// BC-E-545 and nothing is saved (BC-BR-545). Leave it out.
    /// </summary>
    public decimal? TaxAmt { get; init; }
}

/// <summary>
/// The item by code, for the customer and ship-to state of the order. SoDt picks valid exemption certificates (default today).
/// TaxIncluded is the order's VAT included flag: a taxed line's price then includes VAT (BC-BR-552).
/// </summary>
public sealed record SalesOrderLineDefaultsQuery(long CustomerId, string ItemCd, string? ShipState, DateOnly? SoDt, bool? TaxIncluded = null);

/// <summary>
/// Values of a new line (SD-BR-016, 033, 401, 405). Warning is BC-W-525 when the ship-to state has only expired exemption
/// certificates.
/// </summary>
public sealed record SalesOrderLineDefaultsDto(
    long ItemId,
    string ItemCd,
    string? ItemName,
    string? Unit,
    decimal SoQty,
    decimal SoPrc,
    decimal? StdPrc,
    string? DcCd,
    decimal DcRate,
    long? TaxCodeId,
    string? Warning);

/// <summary>A discount code and its rate, a negative percentage (SD-BR-404).</summary>
public sealed record SalesOrderDiscountRateDto(string DcCd, decimal DcRate);

/// <summary>
/// Customer and ship-to of the order the file adds to, and the file kind (<see cref="SalesOrderLineFileKind"/>). TaxIncluded is the
/// order's VAT included flag for the line prices (BC-BR-552).
/// </summary>
public sealed record SalesOrderLineFileQuery(long CustomerId, string Kind, string? ShipState, DateOnly? SoDt, bool? TaxIncluded = null);

/// <summary>Customer and ship-to of the order a barcode file adds to (SD-UC-045), and its VAT included flag (BC-BR-552).</summary>
public sealed record SalesOrderBarcodeUploadQuery(long CustomerId, string? ShipState, DateOnly? SoDt, bool? TaxIncluded = null);

/// <summary>A file row that cannot be used: line number, the row as read and the reason (FORMAT, QTY, NOT_FOUND, NOT_IN_USE).</summary>
public sealed record SalesOrderLineFileErrorDto(int LineNo, string Value, string Reason);

/// <summary>
/// Lines to add to the grid, in file order with the file quantity (SD-BR-020), or the error rows and no lines (SD-BR-019,
/// the screen shows SD-E-019). Nothing is saved (SD-BR-021).
/// </summary>
public sealed record SalesOrderLineFileResult(IReadOnlyList<SalesOrderLineDefaultsDto> Lines, IReadOnlyList<SalesOrderLineFileErrorDto> Errors);

/// <summary>
/// The customer of the order the file adds to (required, SD-BR-021) and its ship-to state and order date for the line tax
/// defaults (default: the customer's ship-to state and today). TaxIncluded is the order's VAT included flag for the line prices
/// (BC-BR-552).
/// </summary>
public sealed record SalesOrderLineUploadQuery(long? CustomerId, string? ShipState = null, DateOnly? SoDt = null, bool? TaxIncluded = null);

/// <summary>
/// A line candidate of the file: its file line number, the item, the file quantity, the customer's price (SD-BR-401) and
/// SoAmt = SoQty × SoPrc (SD-BR-020), with the other new line defaults (SD-BR-033, SD-BR-405).
/// </summary>
public sealed record SalesOrderUploadLineDto(
    int LineNo,
    long ItemId,
    string ItemCd,
    string? ItemName,
    string? Unit,
    decimal SoQty,
    decimal SoPrc,
    decimal SoAmt,
    decimal? StdPrc,
    string? DcCd,
    decimal DcRate,
    long? TaxCodeId,
    string? Warning);

/// <summary>
/// Line candidates in file order, or the error rows and no lines (SD-BR-019, the screen shows SD-E-019). Nothing is saved
/// (SD-BR-021).
/// </summary>
public sealed record SalesOrderLineUploadResult(IReadOnlyList<SalesOrderUploadLineDto> Lines, IReadOnlyList<SalesOrderLineFileErrorDto> Errors);

/// <summary>The customer and document currency of the order that takes quotation lines (SD-BR-657).</summary>
public sealed record SalesOrderOpenQuotationLinesQuery(long CustomerId, string CurrencyCode);

/// <summary>
/// A quotation line the order can take (SD-BR-657): of an OP quotation of the same customer and currency, with RemainingQty =
/// Qty − ConvertedQty above 0. The order line uses its Prc, DcCd, DcRate and TaxCodeId as they are.
/// </summary>
public sealed record OpenQuotationLineDto(
    long QuotationLineId,
    long QuotationId,
    string QuotationNo,
    DateOnly QuotationDt,
    DateOnly ValidTo,
    int Seq,
    long ItemId,
    string? ItemCd,
    string? ItemName,
    string? Unit,
    decimal Qty,
    decimal ConvertedQty,
    decimal RemainingQty,
    decimal Prc,
    string? DcCd,
    decimal DcRate,
    long TaxCodeId);

/// <summary>
/// The order that takes cart lines: its customer (for the price, discount and tax defaults), ship-to state, order date and VAT
/// included flag, as for <see cref="SalesOrderLineDefaultsQuery"/>. CartNo is a CART_NO code; null reads every cart number of the
/// signed-in user.
/// </summary>
public sealed record SalesOrderCartLinesQuery(long CustomerId, int? CartNo, string? ShipState = null, DateOnly? SoDt = null, bool? TaxIncluded = null);

/// <summary>A cart line as a new order line: the cart line (bc_cart_item.id, cart number, sequence) and the line values with the cart quantity.</summary>
public sealed record SalesOrderCartLineDto(long CartItemId, int CartNo, int Seq, SalesOrderLineDefaultsDto Line);

/// <summary>A cart line the order cannot take: cart number, sequence, item code (null when the item no longer exists) and reason (NOT_FOUND, NOT_IN_USE). It stays in the cart.</summary>
public sealed record SalesOrderCartSkipDto(int CartNo, int Seq, string? ItemCd, string Reason);

/// <summary>
/// The signed-in user's cart lines in cart number and sequence order (SD-BR-601), as new order lines with the customer's price
/// (SD-BR-401), discount (SD-BR-405) and tax code (SD-BR-033), and the lines skipped. Nothing is saved and the cart does not
/// change until the order is saved (SD-BR-011).
/// </summary>
public sealed record SalesOrderCartLinesResult(IReadOnlyList<SalesOrderCartLineDto> Lines, IReadOnlyList<SalesOrderCartSkipDto> Skipped);

/// <summary>
/// Confirms one draft order (document-state.md 3, BC-BR-605): POST {Base}/{id}/confirm. Version is the updatedAt the order was read
/// with. ConfirmCreditLimit answers SD-W-309 (SD-BR-309). The ship-to and price level questions of a screen save are not asked:
/// confirming changes no customer or price level.
/// </summary>
public sealed record ConfirmSalesOrderRequest(DateTimeOffset Version, bool? ConfirmCreditLimit = null);
