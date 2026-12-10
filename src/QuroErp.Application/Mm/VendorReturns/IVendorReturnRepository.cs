using System.Data;
using QuroErp.Contracts.Mm.VendorReturns;
using QuroErp.Domain.Mm.VendorReturns;

namespace QuroErp.Application.Mm.VendorReturns;

/// <summary>mm_vendor_return row with the receipt number and the vendor name.</summary>
public sealed record VendorReturnRow(
    long Id, string ReturnNo, long GoodsReceiptId, string GrNo, long VendorId, string? VendorName, long BusinessPlaceId,
    DateOnly ReturnDt, string Status, DateOnly? VoidDt, string? Remarks, DateTimeOffset UpdatedAt, DateTimeOffset? CreatedAt,
    string? CreatedBy, string? UpdatedBy);

/// <summary>mm_vendor_return_line row with the codes it names.</summary>
public sealed record VendorReturnLineRow(
    long Id, int Seq, long GoodsReceiptLineId, int GrSeq, long ItemId, string? ItemCd, string? ItemName, string? Unit, long WarehouseId,
    string? WarehouseCode, long LocationId, string? LocationCode, long LotId, string? LotNo, decimal ReturnQty, decimal DebitQty,
    decimal CostPrc);

/// <summary>The Debit Memo a vendor return made (mm_supplier_invoice type DM).</summary>
public sealed record VendorReturnDebitMemoRow(long Id, string InvoiceNo, string Status, decimal TotAmt, decimal ClsAmt, decimal BalAmt);

/// <summary>A receipt line of an inventory item with its codes and running totals, for "import receipt lines" (MM-BR-783).</summary>
public sealed record ReturnableLineRow(
    long GoodsReceiptLineId, int GrSeq, long ItemId, string? ItemCd, string? ItemName, string? Unit, long WarehouseId,
    string? WarehouseCode, string? LotNo, decimal GrQty, decimal ReturnedQty, decimal InvoicedQty);

/// <summary>Header values of a new return.</summary>
public sealed record VendorReturnWrite(
    long GoodsReceiptId, long VendorId, long BusinessPlaceId, DateOnly ReturnDt, string? Remarks, IReadOnlyList<VendorReturnLine> Lines);

/// <summary>Vendor returns (mm_vendor_return, mm_vendor_return_line, MM-UC-033). Callers pass their own transaction.</summary>
public interface IVendorReturnRepository
{
    /// <summary>Newest return date first.</summary>
    Task<IReadOnlyList<VendorReturnSummaryDto>> SearchAsync(
        VendorReturnSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the header row until the transaction ends.</param>
    Task<VendorReturnRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines in seq order.</summary>
    Task<IReadOnlyList<VendorReturnLineRow>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the Debit Memo row until the transaction ends.</param>
    Task<VendorReturnDebitMemoRow?> FindDebitMemoAsync(
        long vendorReturnId, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Locks the goods receipt row (as supplier invoices and receipt saves do) and reads it. Null when it does not exist.</summary>
    Task<ReturnGoodsReceipt?> LockGoodsReceiptAsync(long goodsReceiptId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The receipt's item lines with their item, lot, running totals and GR movement price (MM-BR-783, MM-BR-785).</summary>
    Task<IReadOnlyList<ReturnReceiptLine>> FindReceiptLinesAsync(
        long goodsReceiptId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Inventory item lines of the receipt with their codes, in line order (MM-BR-783).</summary>
    Task<IReadOnlyList<ReturnableLineRow>> FindReturnableLinesAsync(
        long goodsReceiptId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The invoice lines (type INV) that matched the receipt lines, newest invoice first (MM-BR-787).</summary>
    Task<IReadOnlyList<DebitSource>> FindDebitSourcesAsync(
        IReadOnlyCollection<long> goodsReceiptLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new header id and the line ids by seq.</returns>
    Task<(long Id, IReadOnlyDictionary<int, long> LineIds)> InsertAsync(
        string returnNo, VendorReturnWrite write, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Adds to mm_goods_receipt_line.returned_qty and invoiced_qty (negative to take back, MM-BR-786, MM-BR-789).</summary>
    Task AddReceiptLineQtyAsync(
        IReadOnlyDictionary<long, (decimal Returned, decimal Invoiced)> qtyByReceiptLine, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Writes the Debit Memo of a return (type DM) and its lines linked to the return lines (MM-BR-787).</summary>
    /// <param name="returnLineIds">The return line ids by return seq.</param>
    /// <returns>The new supplier invoice id.</returns>
    Task<long> InsertDebitMemoAsync(
        string invoiceNo, long businessPlaceId, long vendorReturnId, DebitMemo memo, IReadOnlyDictionary<int, long> returnLineIds,
        string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Sets status VO and the void date (MM-BR-789).</summary>
    /// <returns>False when the header changed after updatedAt.</returns>
    Task<bool> VoidAsync(
        long id, DateTimeOffset updatedAt, DateOnly voidDt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Sets the Debit Memo's status VO and its balance 0 (MM-BR-761, MM-BR-789).</summary>
    Task VoidDebitMemoAsync(long supplierInvoiceId, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Original movements of the type with this reference not reversed yet (MM-BR-601).</summary>
    Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        string movType, string refKey, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
