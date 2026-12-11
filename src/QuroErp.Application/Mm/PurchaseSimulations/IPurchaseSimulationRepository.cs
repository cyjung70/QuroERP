using System.Data;
using QuroErp.Contracts.Mm.PurchaseSimulations;
using QuroErp.Domain.Mm.PurchaseSimulations;

namespace QuroErp.Application.Mm.PurchaseSimulations;

/// <summary>
/// Which items the source list reads (MM-BR-501). ItemIds, when given, reads exactly those items whatever their reorder point
/// (a save calculates the rows the user saw again); otherwise the class, code prefix and validity filter apply and only items
/// with a reorder point above 0 are read. Items of <see cref="PurchaseSimulationRules.ExcludedItemTypes"/> are never read.
/// </summary>
public sealed record SimulationItemFilter(string? ItemClass, string? ItemCdPrefix, string? ValidFlag, IReadOnlyCollection<long>? ItemIds = null);

/// <summary>mm_purchase_simulation row with its line count.</summary>
public sealed record PurchaseSimulationRow(
    long Id, string PsNo, DateOnly PsDt, string? Remarks, int LineCount, DateTimeOffset UpdatedAt, DateTimeOffset? CreatedAt,
    string? CreatedBy, string? UpdatedBy);

/// <summary>mm_purchase_simulation_line row with the item code and name.</summary>
public sealed record PurchaseSimulationLineRow(
    long Id, int Seq, long ItemId, string? ItemCd, string? ItemName, decimal M2Qty, decimal M1Qty, decimal M0Qty, decimal OpenSoQty,
    decimal OpenPoQty, decimal RopQty, decimal OnhandQty, decimal EstimatedPoQty, decimal OrderQty);

/// <summary>A line to insert: the calculated row (stored as calculated) and the order quantity (MM-BR-510).</summary>
public sealed record PurchaseSimulationLineWrite(SimulationSource Source, decimal OrderQty);

/// <summary>Purchase simulations (MM-UC-002). Callers pass their own transaction.</summary>
public interface IPurchaseSimulationRepository
{
    /// <summary>Items in item class, item code order.</summary>
    Task<IReadOnlyList<SimulationItem>> FindItemsAsync(
        SimulationItemFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Sales invoice line quantities of the items dated from <paramref name="fromDt"/> to <paramref name="toDt"/> (MM-BR-502).</summary>
    Task<IReadOnlyList<SimulationSale>> FindSalesAsync(
        IReadOnlyCollection<long> itemIds, DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines of the sales orders that are not closed: so_qty and ship_qty (MM-BR-503).</summary>
    Task<IReadOnlyList<SimulationOpenLine>> FindOpenSalesOrderLinesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines of the purchase orders that can still be received: po_qty and the received quantity (MM-BR-504).</summary>
    Task<IReadOnlyList<SimulationOpenLine>> FindOpenPurchaseOrderLinesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Newest first (ps_dt, ps_no), at most <paramref name="limit"/> rows (MM-BR-511).</summary>
    Task<IReadOnlyList<PurchaseSimulationRow>> SearchAsync(
        PurchaseSimulationSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <param name="forUpdate">Locks the header row until the transaction ends.</param>
    Task<PurchaseSimulationRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Lines in seq order.</summary>
    Task<IReadOnlyList<PurchaseSimulationLineRow>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Adds the header and its lines numbered 1..n.</summary>
    /// <returns>The new id.</returns>
    Task<long> InsertAsync(
        string psNo, DateOnly psDt, string? remarks, IReadOnlyList<PurchaseSimulationLineWrite> lines, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the remarks and the order quantity of the kept lines, and deletes the other lines. The calculated values stay.
    /// </summary>
    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/>.</returns>
    Task<bool> UpdateAsync(
        long id, string? remarks, IReadOnlyList<UpdatePurchaseSimulationLineRequest> lines, DateTimeOffset updatedAt, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the simulation and its lines.</summary>
    /// <returns>false when updated_at no longer equals <paramref name="updatedAt"/>.</returns>
    Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
