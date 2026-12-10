using System.Data;
using QuroErp.Application.Bc.Items;
using QuroErp.Domain.Bc.Items;

namespace QuroErp.Api.Tests.Bc.Items;

/// <summary>Alternate item group 601 (BOLT) holds item groups B100 (R and G), B200 (G only) and B300 (R, inactive).</summary>
public sealed class InMemoryAlternateItemListRepository : IAlternateItemListRepository
{
    public const long BoltId = InMemoryAlternateItemGroupRepository.BoltId;

    private static readonly AlternateListItem[] Bolt =
    [
        new("B300", "B300", "PART", "R", "N", 9m, 0m),
        new("B100", "B100", "PART", "R", "Y", 10m, 7.5m),
        new("B100", "B100G", "PART", "G", "Y", 12m, 3m),
        new("B200", "B200G", "PART", "G", "Y", 15m, 1m),
    ];

    public Task<IReadOnlyList<AlternateListItem>> FindItemsAsync(
        long alternateItemGroupId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AlternateListItem>>(alternateItemGroupId == BoltId ? Bolt : []);
}
