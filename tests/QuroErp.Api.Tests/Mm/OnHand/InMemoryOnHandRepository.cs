using System.Data;
using QuroErp.Application.Mm.OnHand;

namespace QuroErp.Api.Tests.Mm.OnHand;

/// <summary>
/// mm_onhand keys for the on-hand API tests. Company 1: BOLT (item 1) in MAIN (1) and CONSIGN (2) on the '*' keys, a zero key of
/// BOLT on Location A-01, and the lot managed item MILK (item 2) on Lots L1 and L2 in MAIN. Company 2: item 99 in its warehouse.
/// The SQL is covered by OnHandRepositoryTests on real PostgreSQL; this applies the same filter, order and paging.
/// </summary>
public sealed class InMemoryOnHandRepository : IOnHandRepository
{
    private static readonly (long CompanyId, OnHandListRow Row)[] Keys =
    [
        (1, new(1, "BOLT", "Hex Bolt", "EA", 2, "CONSIGN", "Consignment", 20, "*", 10, "*", null, 4m)),
        (1, new(1, "BOLT", "Hex Bolt", "EA", 1, "MAIN", "Main", 10, "*", 10, "*", null, 12m)),
        (1, new(1, "BOLT", "Hex Bolt", "EA", 1, "MAIN", "Main", 11, "A-01", 10, "*", null, 0m)),
        (1, new(2, "MILK", "Milk", "BOX", 1, "MAIN", "Main", 10, "*", 22, "L2", new DateOnly(2027, 3, 1), 3m)),
        (1, new(2, "MILK", "Milk", "BOX", 1, "MAIN", "Main", 10, "*", 21, "L1", new DateOnly(2027, 2, 1), 5m)),
        (2, new(99, "OTHER", "Other", "EA", 90, "WH", "Other warehouse", 90, "*", 90, "*", null, 7m)),
    ];

    public Task<(IReadOnlyList<OnHandListRow> Rows, int Total)> SearchAsync(
        long? itemId, long? warehouseId, int offset, int limit, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var rows = Keys
            .Where(k => k.CompanyId == companyId && k.Row.OnHandQty != 0m
                        && (itemId is null || k.Row.ItemId == itemId) && (warehouseId is null || k.Row.WarehouseId == warehouseId))
            .Select(k => k.Row)
            .OrderBy(r => r.ItemCd, StringComparer.Ordinal).ThenBy(r => r.WarehouseCode, StringComparer.Ordinal)
            .ThenBy(r => r.LocationCode, StringComparer.Ordinal).ThenBy(r => r.LotNo, StringComparer.Ordinal)
            .ToList();
        return Task.FromResult<(IReadOnlyList<OnHandListRow>, int)>(([.. rows.Skip(offset).Take(limit)], rows.Count));
    }
}
