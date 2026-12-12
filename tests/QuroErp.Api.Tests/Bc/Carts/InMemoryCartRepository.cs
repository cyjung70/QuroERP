using System.Data;
using QuroErp.Application.Bc.Carts;
using QuroErp.Domain.Bc.Carts;

namespace QuroErp.Api.Tests.Bc.Carts;

/// <summary>
/// Cart lines in memory. Item groups: CBOLT (CBOLT plating R, CBOLTG plating G), CNUT (CNUT without plating), COLD (COLD plating R
/// not in use, COLDG plating G). Reads of the cart content (BC-UC-020) see fixed lines instead: the signed-in admin's (id 7) in carts
/// 1 and 2, out of order, and a line of another user (id 16); every line of the cart number comes back, so the service's own filter
/// is what keeps other users' lines out. The SQL is covered by the repository tests on real PostgreSQL.
/// </summary>
public sealed class InMemoryCartRepository : ICartRepository
{
    private readonly Lock _lock = new();

    private readonly (string GroupCd, CartCandidate Item)[] _items =
    [
        ("CBOLT", new(610, "CBOLT", "R", "Y")), ("CBOLT", new(611, "CBOLTG", "G", "Y")),
        ("CNUT", new(620, "CNUT", null, "Y")),
        ("COLD", new(630, "COLD", "R", "N")), ("COLD", new(631, "COLDG", "G", "Y")),
    ];

    private readonly List<NewCartLine> _lines = [];

    private static readonly CartLine[] ContentLines =
    [
        new(7, 2, 1, 1, "BOLT", "Hex Bolt", 1m),
        new(7, 1, 2, 2, "NUT", "Nut", 2m),
        new(7, 1, 1, 3, "WASHER", "Washer", 5m),
        new(7, 1, 3, 1, "BOLT", "Hex Bolt", 4m),
        new(16, 1, 1, 1, "BOLT", "Hex Bolt", 9m),
    ];

    /// <summary>The user and cart number of the last content read.</summary>
    public (long AppUserId, int? CartNo)? LastRead { get; private set; }

    public Task<IReadOnlyList<CartLine>> FindLinesAsync(
        long appUserId, int? cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastRead = (appUserId, cartNo);
        return Task.FromResult<IReadOnlyList<CartLine>>([.. ContentLines.Where(l => cartNo is null || l.CartNo == cartNo)]);
    }

    /// <summary>The stored lines, in insert order.</summary>
    public IReadOnlyList<NewCartLine> Lines
    {
        get
        {
            lock (_lock)
            {
                return [.. _lines];
            }
        }
    }

    public Task<CartTotals> GetTotalsAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var cart = _lines.Where(l => l.AppUserId == appUserId && l.CartNo == cartNo).ToList();
            return Task.FromResult(new CartTotals(cart.Sum(l => l.Qty), cart.Count));
        }
    }

    public Task<IReadOnlyList<CartCandidate>> FindGroupItemsAsync(
        string itemGroupCd, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CartCandidate>>(_items.Where(i => i.GroupCd == itemGroupCd).Select(i => i.Item).ToList());

    public Task LockAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task<int?> GetMaxSeqAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(_lines.Where(l => l.AppUserId == appUserId && l.CartNo == cartNo).Select(l => (int?)l.Seq).Max());
        }
    }

    public Task InsertAsync(NewCartLine line, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _lines.Add(line);
        }
        return Task.CompletedTask;
    }

    public Task ClearAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _lines.RemoveAll(l => l.AppUserId == appUserId && l.CartNo == cartNo);
        }
        return Task.CompletedTask;
    }
}
