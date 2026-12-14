using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// Two items of item class HW for the inventory aging API tests: BOLT with 12 delivered on 2026-11-10 and NUT with 2 never
/// delivered, and CABLE of class CB with 5 delivered on 2026-08-01. The SQL is covered by InventoryAgingRepositoryTests on real
/// PostgreSQL; this checks the filters it is given.
/// </summary>
public sealed class InMemoryInventoryAgingRepository : IInventoryAgingRepository
{
    private static readonly InventoryAgingItem[] Items =
    [
        new(1, "BOLT", "Hex Bolt", "HW", 12m, new DateOnly(2026, 11, 10)),
        new(2, "NUT", "Nut", "HW", 2m, null),
        new(3, "CABLE", "Cable", "CB", 5m, new DateOnly(2026, 8, 1)),
    ];

    public Task<string?> FindCloseYearMonthAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(null);

    public Task<string?> FindWarehouseCodeAsync(long warehouseId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(warehouseId == 1 ? "MAIN" : null);

    public Task<IReadOnlyList<InventoryAgingItem>> FindAsync(
        InventoryAgingFilter filter, InventoryStatementPeriod period, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<InventoryAgingItem>>(
            [.. Items.Where(i => filter.ItemClass is null || i.ItemClass == filter.ItemClass)]);
}
