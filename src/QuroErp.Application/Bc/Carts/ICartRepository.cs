using System.Data;
using QuroErp.Domain.Bc.Carts;

namespace QuroErp.Application.Bc.Carts;

/// <summary>Total quantity and line count of one cart.</summary>
public sealed record CartTotals(decimal TotalQty, int LineCount);

/// <summary>A new cart line (SD-BR-603).</summary>
public sealed record NewCartLine(long AppUserId, int CartNo, int Seq, long ItemId, decimal Qty);

/// <summary>
/// bc_cart_item rows of one user and cart number (BC-UC-017). Every method takes the user, so no call reaches another user's cart
/// (SD-BR-601).
/// </summary>
public interface ICartRepository
{
    Task<CartTotals> GetTotalsAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The items of the item group (bc_item.item_group_cd, MM-BR-808).</summary>
    Task<IReadOnlyList<CartCandidate>> FindGroupItemsAsync(string itemGroupCd, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Locks the cart until the transaction ends, so two adds never take the same sequence (SD-BR-603).</summary>
    Task LockAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The highest sequence of the cart, or null when it is empty.</summary>
    Task<int?> GetMaxSeqAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task InsertAsync(NewCartLine line, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes every line of the cart (SD-BR-604).</summary>
    Task ClearAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
