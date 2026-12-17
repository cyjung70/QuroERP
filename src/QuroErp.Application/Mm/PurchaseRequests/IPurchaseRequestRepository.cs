using System.Data;
using QuroErp.Contracts.Mm.PurchaseRequests;
using QuroErp.Domain.Mm.PurchaseRequests;

namespace QuroErp.Application.Mm.PurchaseRequests;

/// <summary>mm_purchase_request row with the requester's name and the number of lines.</summary>
public sealed record PurchaseRequestRow(
    long Id, string RequestNo, string Status, long RequesterId, string? RequesterName, DateOnly RequestDt, DateOnly NeedDt,
    string? Remarks, int LineCount, DateTimeOffset UpdatedAt, DateTimeOffset CreatedAt, string CreatedBy, string UpdatedBy);

/// <summary>mm_purchase_request_line row with the item, warehouse and vendor names.</summary>
public sealed record PurchaseRequestLineRow(
    long Id, int Seq, long ItemId, string? ItemCd, string? ItemName, string? Unit, decimal Qty, long WarehouseId, string? WarehouseName,
    long? VendorId, string? VendorName, decimal OrderedQty);

/// <summary>A request to insert or update: header and lines in screen order (MM-BR-551).</summary>
public sealed record PurchaseRequestWrite(PurchaseRequestHeader Header, IReadOnlyList<PurchaseRequestLineInput> Lines);

/// <summary>A request line a purchase order links (MM-BR-554) with its request's number and status.</summary>
public sealed record PurchaseRequestLinkTarget(
    long Id, long PurchaseRequestId, string RequestNo, string Status, int Seq, long ItemId, decimal Qty, long? VendorId);

/// <summary>A request line with its request's status, for the status after a purchase order change (MM-BR-553).</summary>
public sealed record PurchaseRequestStatusInput(long PurchaseRequestId, string Status, decimal OrderedQty);

/// <summary>An open request line row for "요청 가져오기" (MM-BR-554).</summary>
public sealed record OpenPurchaseRequestLineRow(
    long PurchaseRequestLineId, long PurchaseRequestId, string RequestNo, string Status, int Seq, DateOnly RequestDt, DateOnly NeedDt,
    string? RequesterName, long ItemId, string? ItemCd, string? ItemName, string? Unit, decimal Qty, decimal OrderedQty,
    long WarehouseId, string? WarehouseName, long? VendorId);

/// <summary>Purchase requests (MM-UC-031) of the signed-in company. Callers pass their own transaction.</summary>
public interface IPurchaseRequestRepository
{
    /// <summary>Newest first (request_dt, request_no), at most <paramref name="limit"/> rows.</summary>
    Task<IReadOnlyList<PurchaseRequestRow>> SearchAsync(
        PurchaseRequestSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the header row until the transaction ends.</param>
    Task<PurchaseRequestRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines in seq order.</summary>
    Task<IReadOnlyList<PurchaseRequestLineRow>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>True when the user exists in the company.</summary>
    Task<bool> UserExistsAsync(long appUserId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>bc_item.type of the items that exist.</summary>
    Task<IReadOnlyDictionary<long, string>> FindItemTypesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The warehouses among <paramref name="warehouseIds"/> that are in use.</summary>
    Task<IReadOnlySet<long>> FindUsableWarehousesAsync(
        IReadOnlyCollection<long> warehouseIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The vendors among <paramref name="vendorIds"/> that exist.</summary>
    Task<IReadOnlySet<long>> FindVendorsAsync(
        IReadOnlyCollection<long> vendorIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new id. The request starts OP (MM-BR-553).</returns>
    Task<long> InsertAsync(
        string requestNo, PurchaseRequestWrite request, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the header and the lines: lines with an Id are updated, others added, missing ones deleted. Ordered quantities and
    /// the status stay.
    /// </summary>
    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/> or a line id is not one of the request's.</returns>
    Task<bool> UpdateAsync(
        long id, PurchaseRequestWrite request, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/>.</returns>
    Task<bool> SetStatusAsync(
        long id, string status, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the request and its lines.</summary>
    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/>.</returns>
    Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Request lines that are not closed, have something remaining and whose wished vendor is <paramref name="vendorId"/> or empty
    /// (MM-BR-554), oldest request first.
    /// </summary>
    Task<IReadOnlyList<OpenPurchaseRequestLineRow>> FindOpenLinesAsync(
        long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The request lines with their request's number and status. Locks their request headers in id order until the transaction ends,
    /// so two orders cannot take the same remaining quantity.
    /// </summary>
    Task<IReadOnlyList<PurchaseRequestLinkTarget>> LockLinkTargetsAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Locks the request headers of the request lines in id order until the transaction ends (MM-BR-555), the same lock as
    /// <see cref="LockLinkTargetsAsync"/>; locking again in the same transaction changes nothing.
    /// </summary>
    Task LockRequestsAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Every purchase order line linked to the request lines, with its order's status (MM-BR-555).</summary>
    Task<IReadOnlyList<PurchaseRequestOrderLink>> FindOrderLinksAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Sets ordered_qty of each request line (MM-BR-555).</summary>
    Task SetOrderedQtyAsync(
        IReadOnlyDictionary<long, decimal> orderedQtys, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Every line of the requests that contain <paramref name="requestLineIds"/>, with its request's status.</summary>
    Task<IReadOnlyList<PurchaseRequestStatusInput>> FindStatusInputsAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Sets the status a purchase order change gives (MM-BR-553); updated_at stays, so the request screen is not stale.</summary>
    Task RecalculateStatusAsync(long id, string status, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
