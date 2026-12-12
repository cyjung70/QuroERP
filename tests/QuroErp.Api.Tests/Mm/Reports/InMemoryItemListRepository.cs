using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// Three items for the item stock list API tests: BOLT (HW, on hand 12), NUT (HW, on hand -2) and PANEL (FR, unused, on hand 0). The
/// SQL is covered by ItemListRepositoryTests on real PostgreSQL; this applies the filter it is given and keeps the last one.
/// </summary>
public sealed class InMemoryItemListRepository : IItemListRepository
{
    private static readonly ItemStockListRow[] Items =
    [
        new(2, "NUT", "Nut", "HW", false, -2m, null, 0.5m, 0.2m, 0m, null, null, false),
        new(1, "BOLT", "Hex Bolt", "HW", false, 12m, 20m, 3m, 1.5m, 4m, "A-01", "880001", true),
        new(3, "PANEL", "Panel", "FR", true, 0m, null, null, null, 0m, null, null, false),
    ];

    public ItemListFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<ItemStockListRow>> FindAsync(
        ItemListFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult(Rows(filter));
    }

    public Task<ItemStockListPage> FindPageAsync(
        ItemListFilter filter, int offset, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        var rows = Rows(filter);
        return Task.FromResult(new ItemStockListPage([.. rows.Skip(offset).Take(limit)], rows.Count));
    }

    private static IReadOnlyList<ItemStockListRow> Rows(ItemListFilter filter) =>
    [
        .. ItemStockListRules.Order(Items.Where(i => (filter.ItemClass is null || i.ItemClass == filter.ItemClass)
                                                     && (filter.ItemCdPrefix is null
                                                         || i.ItemCd.StartsWith(filter.ItemCdPrefix, StringComparison.Ordinal))
                                                     && (filter.Valid is null || (filter.Valid == "N") == i.Unused)
                                                     && filter.Stock.Contains(i.OnhandQty)))
            .Take(filter.Rows),
    ];
}
