namespace QuroErp.Contracts.Mm.PurchaseOrders;

/// <summary>Purchase order API routes (MM-UC-003).</summary>
public static class PurchaseOrderRoutes
{
    /// <summary>GET list (query <see cref="PurchaseOrderSearchQuery"/>), POST new order; GET, PUT, DELETE {Base}/{id}.</summary>
    public const string Base = "api/mm/purchase-orders";

    /// <summary>POST {Base}/{id}/approve, close and cancel with <see cref="PurchaseOrderActionRequest"/> (MM-BR-020, 022, 023).</summary>
    public const string Approve = "approve";
    public const string Close = "close";
    public const string Cancel = "cancel";

    /// <summary>GET {Base}/{id}/print/purchase-order.pdf and .xlsx: the purchase order form (print-documents.md, MM-BR-021).</summary>
    public const string PrintPdf = "print/purchase-order.pdf";
    public const string PrintXlsx = "print/purchase-order.xlsx";

    /// <summary>GET {Base}/open-request-lines?vendorId: purchase request lines the order can take ("요청 가져오기", MM-BR-554).</summary>
    public const string OpenRequestLines = "open-request-lines";

    /// <summary>Most rows the list returns, newest first.</summary>
    public const int MaxListSize = 200;
}

/// <summary>List and find conditions; all optional. PoNo matches the start of the number.</summary>
public sealed record PurchaseOrderSearchQuery(string? PoNo, long? VendorId, string? Status, DateOnly? FromDt, DateOnly? ToDt);

public sealed record PurchaseOrderSummaryDto(
    long Id, string PoNo, string Status, DateOnly PoDt, long VendorId, string? VendorName, string CurrencyCode, decimal TotPoAmt);

/// <summary>
/// One purchase order. Amounts are computed by the server (MM-BR-015, MM-BR-032): GrossAmt and DcAmt for the totals panel,
/// SupplyAmt + TaxAmt = TotPoAmt, TotBaseAmt in base currency. RevisionNo counts saves after approval (MM-BR-021).
/// ReceivedQty is the quantity received on all lines; anything above 0 blocks edit, delete and cancel (MM-BR-013, 023).
/// CreatedAt, CreatedBy and UpdatedBy are the audit line of the screen; migrated rows may lack them. TaxIncluded: prices and line
/// amounts include VAT, so the supply amount is computed back (BC-BR-544, BC-BR-549); always false in a US company.
/// </summary>
public sealed record PurchaseOrderDto(
    long Id,
    string PoNo,
    string Status,
    long VendorId,
    string? VendorName,
    DateOnly PoDt,
    string CurrencyCode,
    decimal ExchangeRate,
    string? Incoterms,
    DateOnly? DueDt,
    long? WarehouseId,
    string? PaymentTerms,
    string? Buyer,
    string? Remarks,
    decimal GrossAmt,
    decimal DcAmt,
    decimal SupplyAmt,
    decimal TaxAmt,
    decimal TotPoAmt,
    decimal TotBaseAmt,
    int RevisionNo,
    DateTimeOffset? ApprovedAt,
    string? ApprovedBy,
    DateTimeOffset? ClosedAt,
    string? ClosedBy,
    DateTimeOffset? CancelledAt,
    string? CancelledBy,
    decimal ReceivedQty,
    IReadOnlyList<PurchaseOrderLineDto> Lines,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CreatedAt = null,
    string? CreatedBy = null,
    string? UpdatedBy = null,
    bool TaxIncluded = false);

/// <summary>
/// One line. PoAmt = GrossAmt − DcAmt is the supply amount; TaxAmt is an estimate (BC-BR-547). Unit is the item's.
/// PurchaseRequestLineId is the purchase request line it was imported from (MM-BR-554), null otherwise. ReceivedQty is the quantity
/// received on the line and InvoicedQty the part of it on supplier invoices (mcp-server.md 3장).
/// </summary>
public sealed record PurchaseOrderLineDto(
    long Id,
    int Seq,
    long ItemId,
    string? ItemCd,
    string? ItemName,
    decimal PoQty,
    decimal PoPrc,
    decimal GrossAmt,
    decimal DcRate,
    decimal DcAmt,
    decimal PoAmt,
    long TaxCodeId,
    decimal SupplyAmt,
    decimal TaxAmt,
    DateOnly? DueDt,
    long? WarehouseId,
    decimal ReceivedQty,
    string? Unit = null,
    long? PurchaseRequestLineId = null,
    decimal InvoicedQty = 0);

/// <summary>
/// New or changed purchase order. Lines are the whole list in screen order: lines left out are deleted, lines without Id are added.
/// CurrencyCode defaults to the vendor's trade currency, then the base currency (MM-BR-031); ExchangeRate defaults to 1.
/// UpdatedAt is required on PUT. UpdateVendorPrice answers the vendor price question (MM-BR-016): null asks with 422
/// MM-W-016 (confirmField updateVendorPrice) when a price differs from both the standard and the vendor's group price, true
/// also saves those prices to the vendor's price group, false saves the order only. TaxIncluded (VAT included, BC-BR-549~551): null
/// keeps the saved value, and a new order takes the vendor's, then the company default (BC-BR-550); a change recalculates supply
/// and tax with the prices as they are. A VAT included order is not compared with the vendor's group prices, which exclude VAT
/// (BC-BR-552). True in a US company is 400 BC-E-549.
/// </summary>
public sealed record SavePurchaseOrderRequest(
    long VendorId,
    DateOnly PoDt,
    string? CurrencyCode,
    decimal? ExchangeRate,
    string? Incoterms,
    DateOnly? DueDt,
    long? WarehouseId,
    string? PaymentTerms,
    string? Buyer,
    string? Remarks,
    IReadOnlyList<SavePurchaseOrderLineRequest> Lines,
    DateTimeOffset? UpdatedAt,
    bool? UpdateVendorPrice = null,
    bool? TaxIncluded = null)
{
    /// <summary>
    /// Not enterable: the server calculates the tax amount from the tax code and amounts, so any value here is refused with 400
    /// BC-E-545 and nothing is saved (BC-BR-545). Leave it out.
    /// </summary>
    public decimal? TaxAmt { get; init; }
}

/// <summary>
/// One line. DueDt and WarehouseId default to the header's, TaxCodeId to the vendor's default tax code (MM-BR-026, BC-BR-542).
/// DcRate is a percentage from 0 to 100 (MM-BR-025). PurchaseRequestLineId links a new line to the purchase request line it was
/// imported from (MM-BR-554); a saved line keeps the link it was added with, so the value is read for new lines only.
/// </summary>
public sealed record SavePurchaseOrderLineRequest(
    long? Id, long ItemId, string? ItemName, decimal PoQty, decimal PoPrc, decimal DcRate, DateOnly? DueDt, long? WarehouseId, long? TaxCodeId,
    long? PurchaseRequestLineId = null)
{
    /// <summary>
    /// Not enterable: the server calculates the tax amount from the tax code and amounts, so any value here is refused with 400
    /// BC-E-545 and nothing is saved (BC-BR-545). Leave it out.
    /// </summary>
    public decimal? TaxAmt { get; init; }
}

/// <summary>Approve, close or cancel. UpdatedAt must equal the stored value: no unsaved changes (MM-BR-020).</summary>
public sealed record PurchaseOrderActionRequest(DateTimeOffset UpdatedAt);
