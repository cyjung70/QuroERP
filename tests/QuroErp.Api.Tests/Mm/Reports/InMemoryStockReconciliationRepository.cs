using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// Two items for the stock reconciliation API tests: BOLT whose MAIN (1) on-hand is 7 against a ledger balance of 5, and NUT that
/// matches in MAIN and SUB (2). The SQL is covered by StockReconciliationRepositoryTests on real PostgreSQL; this checks the
/// conditions it is given.
/// </summary>
public sealed class InMemoryStockReconciliationRepository : IStockReconciliationRepository
{
    private static readonly StockReconciliationBalance[] Balances =
    [
        new(1, "BOLT", "Hex Bolt", 1, "MAIN", 7m, 5m),
        new(2, "NUT", "Nut", 1, "MAIN", 2m, 2m),
        new(2, "NUT", "Nut", 2, "SUB", 1m, 1m),
    ];

    private static readonly StockReconciliationItem[] Items = [new(1, "BOLT", "Hex Bolt", 7m, 7m), new(2, "NUT", "Nut", 3m, 3m)];

    public Task<IReadOnlyList<StockReconciliationBalance>> FindBalancesAsync(
        long? warehouseId, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StockReconciliationBalance>>(
            [.. Balances.Where(b => (warehouseId is null || b.WarehouseId == warehouseId) && (itemId is null || b.ItemId == itemId))]);

    public Task<IReadOnlyList<StockReconciliationItem>> FindItemsAsync(
        long? warehouseId, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StockReconciliationItem>>(
            [.. Items.Where(i => (itemId is null || i.ItemId == itemId)
                                 && (warehouseId is null || Balances.Any(b => b.ItemId == i.ItemId && b.WarehouseId == warehouseId)))]);

    public Task<string?> FindWarehouseCodeAsync(long warehouseId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Balances.FirstOrDefault(b => b.WarehouseId == warehouseId)?.WarehouseCode);

    public Task<string?> FindItemCodeAsync(long itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(i => i.ItemId == itemId)?.ItemCd);
}
