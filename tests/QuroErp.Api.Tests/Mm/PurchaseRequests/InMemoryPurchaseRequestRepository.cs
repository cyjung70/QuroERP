using System.Data;
using QuroErp.Application.Mm.PurchaseRequests;
using QuroErp.Contracts.Mm.PurchaseRequests;
using QuroErp.Domain.Mm.PurchaseRequests;

namespace QuroErp.Api.Tests.Mm.PurchaseRequests;

/// <summary>
/// Purchase requests in memory for the save API tests (MM-BR-551): item 1 is an inventory item, warehouse 1 is in use and no vendor
/// exists. Purchase order links are not used here.
/// </summary>
public sealed class InMemoryPurchaseRequestRepository : IPurchaseRequestRepository
{
    private static readonly DateTimeOffset Saved = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

    private readonly Lock _gate = new();
    private readonly Dictionary<long, (PurchaseRequestRow Row, IReadOnlyList<PurchaseRequestLineRow> Lines)> _rows = [];
    private long _nextId;
    private long _nextLineId;

    public Task<IReadOnlyList<PurchaseRequestRow>> SearchAsync(
        PurchaseRequestSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<PurchaseRequestRow>>([.. _rows.Values.Select(r => r.Row)]);
        }
    }

    public Task<PurchaseRequestRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_rows.TryGetValue(id, out var r) ? r.Row : null);
        }
    }

    public Task<IReadOnlyList<PurchaseRequestLineRow>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_rows.TryGetValue(id, out var r) ? r.Lines : []);
        }
    }

    public Task<IReadOnlyDictionary<long, string>> FindItemTypesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<long, string>>(itemIds.Where(id => id == 1).ToDictionary(id => id, _ => "INVENTORY"));

    public Task<IReadOnlySet<long>> FindUsableWarehousesAsync(
        IReadOnlyCollection<long> warehouseIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<long>>(warehouseIds.Where(id => id == 1).ToHashSet());

    public Task<IReadOnlySet<long>> FindVendorsAsync(
        IReadOnlyCollection<long> vendorIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());

    public Task<long> InsertAsync(
        string requestNo, PurchaseRequestWrite request, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var id = ++_nextId;
            var h = request.Header;
            var row = new PurchaseRequestRow(
                id, requestNo, "OP", h.RequesterId, "user-" + h.RequesterId, h.RequestDt, h.NeedDt ?? h.RequestDt, h.Remarks,
                request.Lines.Count, Saved, Saved, user, user);
            _rows[id] = (row, Lines(request));
            return Task.FromResult(id);
        }
    }

    public Task<bool> UpdateAsync(
        long id, PurchaseRequestWrite request, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_rows.TryGetValue(id, out var stored) || stored.Row.UpdatedAt != updatedAt)
            {
                return Task.FromResult(false);
            }
            var h = request.Header;
            var row = stored.Row with
            {
                RequesterId = h.RequesterId,
                RequesterName = "user-" + h.RequesterId,
                RequestDt = h.RequestDt,
                NeedDt = h.NeedDt ?? h.RequestDt,
                Remarks = h.Remarks,
                LineCount = request.Lines.Count,
                UpdatedAt = stored.Row.UpdatedAt.AddSeconds(1),
                UpdatedBy = user,
            };
            _rows[id] = (row, Lines(request));
            return Task.FromResult(true);
        }
    }

    public Task<bool> SetStatusAsync(
        long id, string status, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<OpenPurchaseRequestLineRow>> FindOpenLinesAsync(
        long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<PurchaseRequestLinkTarget>> LockLinkTargetsAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task LockRequestsAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<PurchaseRequestOrderLink>> FindOrderLinksAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task SetOrderedQtyAsync(
        IReadOnlyDictionary<long, decimal> orderedQtys, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<PurchaseRequestStatusInput>> FindStatusInputsAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task RecalculateStatusAsync(long id, string status, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    // A saved line keeps its id when it is sent again; a new line gets the next one
    private List<PurchaseRequestLineRow> Lines(PurchaseRequestWrite request) =>
        [.. request.Lines.Select((l, i) => new PurchaseRequestLineRow(
            l.Id ?? ++_nextLineId, i + 1, l.ItemId, "BOLT", "Bolt", "EA", l.Qty, l.WarehouseId, "Main", l.VendorId, null, 0m))];
}
