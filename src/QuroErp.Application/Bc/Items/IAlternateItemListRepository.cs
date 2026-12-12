using System.Data;
using QuroErp.Domain.Bc.Items;

namespace QuroErp.Application.Bc.Items;

/// <summary>Items for the alternate item list (BC-UC-021).</summary>
public interface IAlternateItemListRepository
{
    /// <summary>Whether the alternate item group exists in the company (SD-BR-608).</summary>
    Task<bool> GroupExistsAsync(long alternateItemGroupId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Every item of the item groups that have an item in the alternate item group, with its stock summed over all warehouses.
    /// Empty when the group is unknown or has no items.
    /// </summary>
    Task<IReadOnlyList<AlternateListItem>> FindItemsAsync(
        long alternateItemGroupId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
