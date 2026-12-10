using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// Two items of item class HW for the inventory statement API tests: BOLT with 10 opening, 5 received and 3 delivered, and NUT with 2
/// opening. The SQL is covered by InventoryStatementRepositoryTests on real PostgreSQL; this checks the filters it is given.
/// </summary>
public sealed class InMemoryInventoryStatementRepository : IInventoryStatementRepository
{
    private static readonly InventoryStatementItem[] Items =
    [
        new(1, "BOLT", "Hex Bolt", "HW", 10m, 30m, 12m, 2m),
        new(2, "NUT", "Nut", "HW", 2m, 1m, 0m, null),
    ];

    private static readonly InventoryStatementMovement[] Movements = [new(1, "GR", 5m), new(1, "DN", -3m)];

    public Task<string?> FindCloseYearMonthAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(null);

    public Task<string?> FindWarehouseCodeAsync(long warehouseId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(warehouseId == 1 ? "MAIN" : null);

    public Task<(IReadOnlyList<InventoryStatementItem> Items, IReadOnlyList<InventoryStatementMovement> Movements)> FindAsync(
        InventoryStatementFilter filter, InventoryStatementPeriod period, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var items = Items.Where(i => (filter.ItemClass is null || i.ItemClass == filter.ItemClass)
                                     && (filter.ItemCdPrefix is null || i.ItemCd.StartsWith(filter.ItemCdPrefix, StringComparison.Ordinal)))
            .ToList();
        return Task.FromResult<(IReadOnlyList<InventoryStatementItem>, IReadOnlyList<InventoryStatementMovement>)>(
            (items, [.. Movements.Where(m => items.Any(i => i.ItemId == m.ItemId))]));
    }
}
