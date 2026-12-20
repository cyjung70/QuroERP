using System.Data;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Sd.Shipments;
using QuroErp.Domain.Common;

namespace QuroErp.Application.Sd.Shipments;

/// <summary>Ship-to of a shipment and its SHIP_AND_BILL invoice, copied from the order (SD-BR-172).</summary>
public sealed record ShipmentShipTo(
    string? ShipName, string? ShipAddr1, string? ShipAddr2, string? ShipCity, string? ShipState, string? ShipZipCode, string? ShipCountry,
    string? ShipPhone);

/// <summary>
/// sd_shipment row with the customer name, order number and the SHIP_AND_BILL invoice number. TaxIncluded is the VAT included
/// flag of its invoice, else of its order (BC-BR-550); a shipment has no flag of its own.
/// </summary>
public sealed record ShipmentRow(
    long Id, string ShipNo, string Status, string BillingFlow, long CustomerId, string? CustomerName, long? SalesOrderId, string? SoNo,
    DateOnly ShipDt, long WarehouseId, string CurrencyCode, decimal ExchangeRate, string? ShipVia, ShipmentShipTo ShipTo, string? Remarks,
    long? SalesInvoiceId, string? SalesInvoiceNo, DateTimeOffset UpdatedAt, DateTimeOffset? CreatedAt, string? CreatedBy, string? UpdatedBy,
    bool TaxIncluded = false, string ConfirmStatus = DocumentConfirmStatus.Confirmed);

/// <summary>
/// sd_shipment_line row with item, warehouse, Location, lot, Pallet, on-hand qty now and the source order or invoice line.
/// ItemType and ShowComponents tell a Kit or Set line and whether its components show (SD-BR-517).
/// </summary>
public sealed record ShipmentLineRow(
    long Id, int Seq, long ItemId, string? ItemCd, string? ItemName, string? Unit, long WarehouseId, string? WarehouseCode, long? LotId,
    string? LotNo, decimal ShipQty, decimal ShipPrc, string? DcCd, decimal DcRate, long TaxCodeId, decimal BilledQty, decimal OnhandQty,
    long? SalesOrderLineId, string? SoNo, int? SoSeq, long? SalesInvoiceLineId, string? DnNo, int? DnSeq, decimal? RemainingQty,
    long? LocationId, string? LocationCode, long? PalletId, string? PalletNo, string? ItemType, bool ShowComponents)
{
    public StoredShipmentLine ToStored() => new(
        Id, Seq, ItemId, ItemName, WarehouseId, ShipQty, ShipPrc, DcCd, DcRate, TaxCodeId, LotId, BilledQty, SalesOrderLineId, SalesInvoiceLineId,
        LocationId, PalletId);
}

/// <summary>A component a Kit line issued (SD-BR-518): the open DN movement of the component with its Location and Lot.</summary>
public sealed record ShipmentKitComponentRow(
    int Seq, long ItemId, string? ItemCd, string? ItemName, string? Unit, decimal Qty, string? LocationCode, string? LotNo);

/// <summary>A component of a Kit or Set item (sd_bom) with its qty per parent, in BOM order.</summary>
public sealed record ShipmentBomRow(long SetItemId, long ItemId, string? ItemCd, string? ItemName, string? Unit, decimal ChildQty);

/// <summary>A Pallet line's Pallet and the line that shipped it, for the SHIP events (MM-BR-913).</summary>
public sealed record ShipmentPalletShip(long PalletId, int Seq, decimal Qty);

/// <summary>What the amount of a listed shipment is calculated from.</summary>
public sealed record ShipmentAmountLineRow(long ShipmentId, int Seq, decimal ShipQty, decimal ShipPrc, decimal DcRate, long TaxCodeId);

/// <summary>Header fields a save writes. SalesOrderId is the first order the lines come from.</summary>
public sealed record ShipmentHeader(
    long CustomerId, long? SalesOrderId, DateOnly ShipDt, long WarehouseId, string CurrencyCode, decimal ExchangeRate, string BillingFlow,
    string? ShipVia, ShipmentShipTo ShipTo, string? Remarks);

/// <summary>The order header values a SHIP_AND_BILL invoice copies (SD-BR-167).</summary>
public sealed record ShipmentOrderTerms(string? Rep, string? Terms, DateOnly? DueDt, string? FreightCharge);

/// <summary>The SHIP_AND_BILL invoice of a shipment: number, amounts and status (SD-BR-104).</summary>
public sealed record ShipmentInvoiceRow(long Id, string DnNo, decimal TotDnAmt, decimal BalAmt, string? Status);

/// <summary>
/// Header of the SHIP_AND_BILL invoice: the shipment's date, ship-to, currency and warehouse and the order's terms. TaxIncluded is
/// written only when the invoice is made (BC-BR-550); later saves keep the invoice's flag. TaxExemptionCertNo is the ship-to
/// state's valid certificate a new direct line was exempted by (BC-BR-525, SD-BR-133); null keeps the invoice's number.
/// </summary>
public sealed record ShipmentInvoiceHeader(
    long CustomerId, long? SalesOrderId, DateOnly DnDt, DateOnly DueDt, string? Terms, string? Rep, string? ShipVia, string? FreightCharge,
    ShipmentShipTo ShipTo, string CurrencyCode, decimal ExchangeRate, long WarehouseId, string? Remarks, bool TaxIncluded = false,
    string? TaxExemptionCertNo = null);

/// <summary>A SHIP_AND_BILL invoice line to insert: one shipment line with its amounts (SD-BR-167).</summary>
public sealed record ShipmentInvoiceLineWrite(
    int Seq, long ItemId, string? ItemName, decimal DnQty, decimal DnPrc, decimal DnAmt, long? SalesOrderLineId, string? DcCd, decimal DcRate,
    long WarehouseId, long TaxCodeId, decimal SupplyAmt, decimal TaxAmt, long ShipmentLineId);

/// <summary>Quantities of the lines of an order, for its status (SD-BR-012).</summary>
public sealed record ShipmentOrderQuantity(long SalesOrderId, string Status, decimal SoQty, decimal ShipQty);

/// <summary>An open order (SD-BR-172) with one of its lines left to ship; the service groups them per order.</summary>
public sealed record OpenOrderLineRow(
    long SalesOrderId, string SoNo, DateOnly SoDt, string CurrencyCode, decimal ExchangeRate, string BillingFlow, string? Rep, string? ShipVia,
    string? ShipName, string? ShipAddr1, string? ShipAddr2, string? ShipCity, string? ShipState, string? ShipZipCode, string? ShipCountry,
    string? ShipPhone, long SalesOrderLineId, int Seq, long ItemId, string? ItemCd, string? ItemName, string? Unit, decimal SoQty, decimal ShipQty,
    decimal SoPrc, string? DcCd, decimal DcRate, long TaxCodeId, long? CustomerId, string? CustomerName, bool LotManaged, bool LocationManaged);

/// <summary>
/// An order or invoice number scanned on the PDA (MM-BR-921, MM-BR-923): its customer, status and billing flow, whether a line has
/// qty left to ship, and the code of the scanned item (null when there is none or no item has the id).
/// </summary>
public sealed record PdaDocumentRow(long? CustomerId, string? Status, string? BillingFlow, bool HasOpenLine, string? ItemCd);

/// <summary>
/// A delivery note line: the item, its warehouse, Location and lot and the shipped qty. Components are the rows printed under a Kit
/// or Set line whose item shows its components (SD-BR-517).
/// </summary>
public sealed record ShipmentPrintLine(
    int Seq, string? ItemCd, string? ItemName, string? Unit, string? WarehouseCode, string? LotNo, decimal ShipQty, string? LocationCode = null,
    IReadOnlyList<ShipmentComponentDto>? Components = null);

/// <summary>Shipments (SD-UC-051) of the company <c>companyId</c> (TASK-CORE-100). Callers pass their own transaction.</summary>
public interface IShipmentRepository
{
    /// <summary>Newest first (ship_dt, ship_no), at most <paramref name="limit"/> rows.</summary>
    Task<IReadOnlyList<ShipmentRow>> SearchAsync(
        ShipmentSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The lines of these shipments, by shipment and seq, for the list's amounts.</summary>
    Task<IReadOnlyList<ShipmentAmountLineRow>> FindAmountLinesAsync(
        IReadOnlyList<long> shipmentIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the header row until the transaction ends.</param>
    Task<ShipmentRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines in seq order.</summary>
    Task<IReadOnlyList<ShipmentLineRow>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Locks the orders of these lines (in id order) and reads the lines with their order.</summary>
    Task<IReadOnlyList<ShipmentOrderLine>> LockOrderLinesAsync(
        IReadOnlyCollection<long> salesOrderLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Locks the invoices of these lines (in id order) and reads the lines with their invoice.</summary>
    Task<IReadOnlyList<ShipmentInvoiceLine>> LockInvoiceLinesAsync(
        IReadOnlyCollection<long> salesInvoiceLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Rep, terms, due date and freight of the order, or null when it does not exist.</summary>
    Task<ShipmentOrderTerms?> FindOrderTermsAsync(long salesOrderId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The VAT included flags of the orders with these ids, and of the orders of these order lines, one per order (BC-BR-550).
    /// </summary>
    Task<IReadOnlyList<bool>> FindOrderTaxIncludedAsync(
        IReadOnlyCollection<long> salesOrderIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken,
        IReadOnlyCollection<long>? salesOrderLineIds = null);

    /// <summary>Item codes of the items with these ids that exist.</summary>
    Task<IReadOnlyDictionary<long, string>> FindItemCodesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The ids among these that are warehouses in use (MM-BR-704).</summary>
    Task<IReadOnlySet<long>> FindUsableWarehousesAsync(
        IReadOnlyCollection<long> warehouseIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>MM-BR-703: the user's default warehouse when in use and not the consignment warehouse, else the company default.</summary>
    Task<long?> FindDefaultWarehouseAsync(string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// DN movements of these lines that are neither reversals nor reversed, in id order. RefKeys are the shipment number and, for a
    /// migrated shipment, the invoice number its movements were posted under.
    /// </summary>
    Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        IReadOnlyCollection<string> refKeys, IReadOnlyCollection<int> seqs,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Whether the shipment has a sales return that is not void (SD-BR-561).</summary>
    Task<bool> HasOpenReturnAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Inserts the header and lines.</summary>
    /// <param name="businessPlaceId">bc_business_place.id of the shipment (BC-BR-321).</param>
    /// <param name="confirmStatus">DR for a draft from the create API, else CF (BC-BR-601).</param>
    /// <returns>The new id and the new line ids by seq.</returns>
    Task<(long Id, IReadOnlyDictionary<int, long> LineIds)> InsertAsync(
        string shipNo, long businessPlaceId, ShipmentHeader header, string status, IReadOnlyList<ShipmentLine> lines, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken, string confirmStatus = DocumentConfirmStatus.Confirmed);

    /// <summary>Deletes a draft shipment and its lines (document-state.md 2: a draft is really deleted).</summary>
    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/> or the shipment is not a draft.</returns>
    Task<bool> DeleteDraftAsync(
        long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Writes the header fields a save can change, deletes these lines (with the SHIP_AND_BILL invoice lines that bill them,
    /// SD-BR-167) and adds the new ones.
    /// </summary>
    /// <returns>The new line ids by seq, or null when updated_at no longer equals <paramref name="updatedAt"/>.</returns>
    Task<IReadOnlyDictionary<int, long>?> UpdateAsync(
        long id, ShipmentHeader header, IReadOnlyCollection<long> deletedLineIds, IReadOnlyList<ShipmentLine> added, DateTimeOffset updatedAt,
        string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Sets the Location and lot the lines issued, by seq (MM-BR-355, MM-BR-713).</summary>
    Task SetLineKeysAsync(
        long id, IReadOnlyDictionary<int, (long LocationId, long LotId)> keyBySeq,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The Pallets with these ids, locked until the transaction ends, in id order.</summary>
    Task<IReadOnlyList<ShipmentPallet>> LockPalletsAsync(
        IReadOnlyCollection<long> palletIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Ships whole Pallets: a SHIP event of minus the qty each, then qty 0 and CLOSED (MM-BR-913, MM-BR-916).</summary>
    Task ShipPalletsAsync(
        IReadOnlyList<ShipmentPalletShip> pallets, DateOnly eventDt, string refKey, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>
    /// Takes a Pallet shipment back (a line delete or Void, MM-BR-913): a SHIP event of plus the line qty, then that qty and
    /// ACTIVE again where the Pallet was.
    /// </summary>
    Task ReturnPalletsAsync(
        IReadOnlyList<ShipmentPalletShip> pallets, DateOnly eventDt, string refKey, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>ACTIVE Pallets of the warehouse whose number starts with palletNo or that hold the item, in number order.</summary>
    Task<IReadOnlyList<ShipmentPalletDto>> FindPalletsAsync(
        ShipmentPalletQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The open component movements of the shipment's Kit lines, by line and movement order (SD-BR-518).</summary>
    Task<IReadOnlyList<ShipmentKitComponentRow>> FindKitComponentsAsync(
        string shipNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The components of these Kit or Set items, in BOM order (SD-BR-517).</summary>
    Task<IReadOnlyList<ShipmentBomRow>> FindBomAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Sets the status and the SHIP_AND_BILL invoice of the shipment.</summary>
    Task SetStatusAsync(
        long id, string status, long? salesInvoiceId, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Voids the shipment: status VO, billed qty of the lines back to 0 (SD-BR-169).</summary>
    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/>.</returns>
    Task<bool> VoidAsync(
        long id, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Adds to sd_sales_order_line.ship_qty (SD-BR-165); a negative qty takes back.</summary>
    Task AddOrderShipQtyAsync(
        IReadOnlyDictionary<long, decimal> qtyByOrderLine, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Adds to sd_sales_order_line.dn_qty (SD-BR-108); a negative qty takes back.</summary>
    Task AddOrderDnQtyAsync(
        IReadOnlyDictionary<long, decimal> qtyByOrderLine, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Adds to sd_sales_invoice_line.shipped_qty (SD-BR-176); a negative qty takes back (SD-BR-177).</summary>
    Task AddInvoiceShippedQtyAsync(
        IReadOnlyDictionary<long, decimal> qtyByInvoiceLine, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Line quantities and status of these orders.</summary>
    Task<IReadOnlyList<ShipmentOrderQuantity>> FindOrderQuantitiesAsync(
        IReadOnlyCollection<long> salesOrderIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task SetOrderStatusAsync(
        long salesOrderId, string status, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the invoice row until the transaction ends.</param>
    Task<ShipmentInvoiceRow?> FindInvoiceAsync(
        long salesInvoiceId, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Inserts the SHIP_AND_BILL invoice header with zero amounts (SD-BR-106, SD-BR-167).</summary>
    /// <returns>The new id.</returns>
    Task<long> InsertInvoiceAsync(
        string dnNo, long businessPlaceId, ShipmentInvoiceHeader header, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Qty, price, discount and tax code of every line of the invoice, by its line number (SD-BR-109).</summary>
    Task<IReadOnlyList<ShipmentInvoiceInput>> FindInvoiceLineInputsAsync(
        long salesInvoiceId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Brings the SHIP_AND_BILL invoice in line with its shipment: adds the new lines, then writes every line's amounts, the header
    /// copy fields and the totals with balance = total and status OP (SD-BR-109). Lines of deleted shipment lines went with them.
    /// </summary>
    Task UpdateInvoiceAsync(
        long salesInvoiceId, ShipmentInvoiceHeader header, IReadOnlyList<ShipmentInvoiceLineWrite> added,
        IReadOnlyList<ShipmentInvoiceLineAmounts> amounts, ShipmentInvoiceTotals totals, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// BC-BR-608: a SHIP_AND_BILL shipment taken back to a draft lets go of its voided invoice, so its confirmation makes a new one:
    /// the invoice lines no longer point at the shipment and order lines, the shipment lines are not billed and the header is OP
    /// without an invoice.
    /// </summary>
    Task DetachInvoiceAsync(long id, long salesInvoiceId, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Voids the SHIP_AND_BILL invoice: line qty and amounts 0, header VO with total and balance 0 (SD-BR-113, SD-BR-169).
    /// </summary>
    Task VoidInvoiceAsync(long salesInvoiceId, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Lines of open orders left to ship, but not of BILL_THEN_SHIP orders (SD-BR-172): of the customer and, when soNo is given,
    /// of that order only (MM-BR-921).
    /// </summary>
    Task<IReadOnlyList<OpenOrderLineRow>> FindOpenOrderLinesAsync(
        long? customerId, string? soNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The order with this number as the PDA scan checks it (MM-BR-921, MM-BR-923), or null; ItemCd is itemId's code.</summary>
    Task<PdaDocumentRow?> FindPdaOrderAsync(
        string soNo, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The invoice with this number as the PDA scan checks it (MM-BR-921, MM-BR-923), or null; ItemCd is itemId's code.</summary>
    Task<PdaDocumentRow?> FindPdaInvoiceAsync(
        string dnNo, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>SHIP_THEN_BILL lines of the customer in this currency left to bill, of shipments not void (SD-BR-115).</summary>
    Task<IReadOnlyList<UnbilledShipmentLineDto>> FindUnbilledLinesAsync(
        long customerId, string currencyCode, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// BILL_THEN_SHIP invoice lines left to ship, of invoices not void (SD-BR-175): of the customer and, when dnNo is given, of that
    /// invoice only (MM-BR-921).
    /// </summary>
    Task<IReadOnlyList<UnshippedInvoiceLineDto>> FindUnshippedInvoiceLinesAsync(
        long? customerId, string? dnNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines of the delivery note in seq order.</summary>
    Task<IReadOnlyList<ShipmentPrintLine>> FindPrintLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
