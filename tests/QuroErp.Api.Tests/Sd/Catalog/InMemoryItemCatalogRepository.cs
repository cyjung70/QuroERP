using System.Data;
using QuroErp.Application.Sd.Catalog;
using QuroErp.Domain.Sd.Catalog;

namespace QuroErp.Api.Tests.Sd.Catalog;

/// <summary>
/// Catalog items in memory. The SQL is covered by ItemCatalogRepositoryTests on real PostgreSQL; this returns every item and
/// remembers the last filter it was asked with. No item at start.
/// </summary>
public sealed class InMemoryItemCatalogRepository : IItemCatalogRepository
{
    private readonly Lock _gate = new();
    private readonly List<ItemCatalogItem> _items = [];

    /// <summary>The filter of the last read.</summary>
    public ItemCatalogFilter? LastFilter { get; private set; }

    public void Add(params ItemCatalogItem[] items)
    {
        lock (_gate)
        {
            _items.AddRange(items);
        }
    }

    public Task<IReadOnlyList<ItemCatalogItem>> FindGroupItemsAsync(
        ItemCatalogFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            LastFilter = filter;
            return Task.FromResult<IReadOnlyList<ItemCatalogItem>>([.. _items]);
        }
    }
}
