using System.Data;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Domain.Mm.GoodsReceipts;
using QuroErp.Domain.Mm.Lots;
using QuroErp.Domain.Mm.PurchaseOrders;
using QuroErp.Domain.Common;

namespace QuroErp.Application.Mm.GoodsReceipts;

/// <summary>mm_goods_receipt row with the vendor name.</summary>
public sealed record GoodsReceiptRow(
    long Id, string GrNo, long VendorId, string? VendorName, DateOnly? GrDt, long WarehouseId, string? RefNo, string? Remarks,
    string CurrencyCode, decimal ExchangeRate, decimal SupplyAmt, decimal TaxAmt, decimal TotGrAmt, decimal TotBaseAmt,
    DateTimeOffset UpdatedAt, DateTimeOffset? CreatedAt, string? CreatedBy, string? UpdatedBy, bool TaxIncluded = false,
    string ConfirmStatus = DocumentConfirmStatus.Confirmed);

/// <summary>
/// mm_goods_receipt_line row with the codes it names, the PO line it came from, its Location and the attributes of its Lot
/// (MM-BR-364). Lot attributes are null for Lot '*'.
/// </summary>
public sealed record GoodsReceiptLineRow(
    long Id, int Seq, long ItemId, string? ItemCd, string? ItemName, string? Unit, long WarehouseId, string? WarehouseCode, long? LotId,
    string? LotNo, decimal GrQty, decimal GrPrc, decimal GrAmt, long TaxCodeId, string? TaxCode, decimal SupplyAmt, decimal TaxAmt,
    bool Deductible, long? PurchaseOrderLineId, string? PoNo, int? PoSeq, decimal? PoQty, decimal? PoReceivedQty, decimal InvoicedQty,
    decimal ReturnedQty, long? LocationId, string? LocationCode, string? SupplierLotNo, DateOnly? MfgDt, DateOnly? ExpiryDt,
    decimal? PalletQty)
{
    public StoredGoodsReceiptLine ToStored() => new(
        Id, Seq, ItemId, ItemName, WarehouseId, LotId, GrQty, GrPrc, TaxCodeId, Deductible, PurchaseOrderLineId, InvoicedQty, ReturnedQty,
        LocationId, PalletQty, new LotAttributes(SupplierLotNo, MfgDt, ExpiryDt));
}

/// <summary>
/// The Lot attributes a receipt line gives its Lot (MM-BR-364). GoodsReceiptLineId links a new Lot to the line that made it
/// (MM-BR-367); null keeps the link.
/// </summary>
public sealed record ReceiptLotWrite(long LotId, LotAttributes Attributes, long? GoodsReceiptLineId);

/// <summary>A row of the receipt list with the line quantities its status is computed from (MM-BR-105).</summary>
public sealed record GoodsReceiptSummaryRow(
    long Id, string GrNo, DateOnly? GrDt, long VendorId, string? VendorName, string CurrencyCode, decimal TotGrAmt, bool AnyInvoiced,
    bool AllInvoiced, string ConfirmStatus);

/// <summary>A PO scanned on the PDA (MM-BR-920): its vendor and status, and the code of the scanned item (null when unknown).</summary>
public sealed record PdaPoRow(long? VendorId, string? Status, string? ItemCd);

public sealed record GoodsReceiptVendorRow(long Id, string? VName, string? CurrencyCode, long? TaxCodeId, bool? TaxIncluded = null);

/// <summary>Header values to write; Lines are the new lines with their computed amounts.</summary>
public sealed record GoodsReceiptWrite(GoodsReceiptHeader Header, GoodsReceiptTotals Totals, IReadOnlyList<GoodsReceiptLine> Lines);

/// <summary>Goods receipts (mm_goods_receipt, mm_goods_receipt_line, MM-UC-004). Callers pass their own transaction.</summary>
public interface IGoodsReceiptRepository
{
    Task<IReadOnlyList<GoodsReceiptSummaryRow>> SearchAsync(
        GoodsReceiptSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the header row until the transaction ends.</param>
    Task<GoodsReceiptRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines in seq order.</summary>
    Task<IReadOnlyList<GoodsReceiptLineRow>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<GoodsReceiptVendorRow?> FindVendorAsync(long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Item type of each item that has one.</summary>
    Task<IReadOnlyDictionary<long, string>> FindItemTypesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The given items with lot management (MM-BR-364).</summary>
    Task<IReadOnlySet<long>> FindLotManagedItemsAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The given warehouses that are in use.</summary>
    Task<IReadOnlySet<long>> FindUsableWarehousesAsync(
        IReadOnlyCollection<long> warehouseIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// MM-BR-703: the user's default warehouse when it is in use and not the consignment warehouse, else the company default.
    /// </summary>
    Task<long?> FindDefaultWarehouseAsync(string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>mm_inventory_setting.over_receipt_mode, null without a setting row (MM-BR-102).</summary>
    Task<string?> FindOverReceiptModeAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Locks the purchase orders of the given PO lines in id order and reads those lines (MM-BR-108). Lines that do not exist are
    /// left out.
    /// </summary>
    Task<IReadOnlyList<ReceiptPoLine>> LockPoLinesAsync(
        IReadOnlyCollection<long> purchaseOrderLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Adds to mm_purchase_order_line.receipt_qty (negative to take back, MM-BR-108).</summary>
    Task AddReceiptQtyAsync(
        IReadOnlyDictionary<long, decimal> qtyByPoLine, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Status code, and ordered and received qty of every line, of each locked purchase order (MM-BR-018).</summary>
    Task<IReadOnlyList<(long PurchaseOrderId, string? Status, decimal PoQty, decimal ReceivedQty)>> FindPoQuantitiesAsync(
        IReadOnlyCollection<long> purchaseOrderIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task SetPoStatusAsync(long purchaseOrderId, PoStatus status, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>MM-BR-110: the standard purchase price of each item.</summary>
    Task SetStandardPricesAsync(
        IReadOnlyDictionary<long, decimal> priceByItem, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new header id.</returns>
    /// <param name="confirmStatus">DR for a draft from the create API, else CF (BC-BR-601).</param>
    Task<long> InsertAsync(
        string grNo, long businessPlaceId, GoodsReceiptWrite receipt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken,
        string confirmStatus = DocumentConfirmStatus.Confirmed);

    /// <summary>
    /// Writes the header, deletes the given lines, writes the supply and tax of the saved lines (computed again with the whole
    /// document, MM-BR-162) and inserts the new lines (Id null).
    /// </summary>
    /// <returns>False when the header changed after updatedAt.</returns>
    Task<bool> UpdateAsync(
        long id, GoodsReceiptWrite receipt, IReadOnlyCollection<long> deletedLineIds, DateTimeOffset updatedAt, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The Location and Lot each new line's GR movement used (MM-BR-713, MM-BR-353).</summary>
    Task SetLineKeysAsync(
        long id, IReadOnlyDictionary<int, (long LocationId, long LotId)> keyBySeq, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Writes the attributes of Lots other than '*' (MM-BR-364) and links new Lots to their line.</summary>
    Task SetLotAttributesAsync(IReadOnlyList<ReceiptLotWrite> lots, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Unlinks the Lots the given lines made, before the lines are deleted (mm_lot.goods_receipt_line_id).</summary>
    Task UnlinkLotsAsync(IReadOnlyCollection<long> lineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Sets updated_at and updated_by only: a save that changed Lot attributes alone (MM-BR-364).</summary>
    /// <returns>False when the header changed after updatedAt.</returns>
    Task<bool> TouchAsync(long id, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Original GR movements of the given lines (ref_key = GR number, ref_seq = line) that are not reversed yet (MM-BR-601).</summary>
    Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        string grNo, IReadOnlyCollection<int> seqs, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>False when the header changed after updatedAt.</returns>
    Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// MM-BR-113: lines of PO and RE orders with remaining qty above 0, PO number and line order; of the vendor, of the order
    /// with this PO number, or both.
    /// </summary>
    Task<IReadOnlyList<OpenPoLineDto>> FindOpenPoLinesAsync(
        long? vendorId, string? poNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>MM-BR-920: the order with this PO number, and the code of itemId when given; null when no order has the number.</summary>
    Task<PdaPoRow?> FindPdaPoAsync(string poNo, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
