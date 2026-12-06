using System.Data;
using QuroErp.Application.Bc.Carts;
using QuroErp.Domain.Bc.Carts;

namespace QuroErp.Api.Tests.Bc.Carts;

/// <summary>
/// Cart lines of the signed-in admin (id 7) in carts 1 and 2, out of order, and a line of another user (id 16). The SQL is covered
/// by CartRepositoryTests on real PostgreSQL; this keeps the user and cart number of the last read and returns every line of the
/// cart number, so the service's own filter is what keeps other users' lines out.
/// </summary>
public sealed class InMemoryCartRepository : ICartRepository
{
    private static readonly CartLine[] Lines =
    [
        new(7, 2, 1, 1, "BOLT", "Hex Bolt", 1m),
        new(7, 1, 2, 2, "NUT", "Nut", 2m),
        new(7, 1, 1, 3, "WASHER", "Washer", 5m),
        new(7, 1, 3, 1, "BOLT", "Hex Bolt", 4m),
        new(16, 1, 1, 1, "BOLT", "Hex Bolt", 9m),
    ];

    /// <summary>The user and cart number of the last read.</summary>
    public (long AppUserId, int? CartNo)? LastRead { get; private set; }

    public Task<IReadOnlyList<CartLine>> FindLinesAsync(
        long appUserId, int? cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastRead = (appUserId, cartNo);
        return Task.FromResult<IReadOnlyList<CartLine>>([.. Lines.Where(l => cartNo is null || l.CartNo == cartNo)]);
    }
}
