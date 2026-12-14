using QuroErp.Domain.Bc.Items;

namespace QuroErp.Domain.Sd.SalesOrders;

/// <summary>A line of the signed-in user's cart as the sales order import reads it: bc_cart_item.id, cart number, sequence, item and quantity.</summary>
public sealed record SalesOrderCartItem(long Id, long AppUserId, int CartNo, int Seq, long? ItemId, decimal Qty);

/// <summary>A cart line the import cannot use: the cart line and the reason (<see cref="SalesOrderLineFile.NotFoundReason"/> or <see cref="SalesOrderLineFile.NotInUseReason"/>).</summary>
public sealed record SalesOrderCartSkip(SalesOrderCartItem Item, string Reason);

/// <summary>
/// Cart lines on a sales order (SD-UC-002 basic flow 4, SD-BR-011, SD-BR-601): the order takes the signed-in user's own cart lines
/// as new lines, and saving the order deletes the cart lines it took in the same transaction.
/// </summary>
public static class SalesOrderCart
{
    /// <summary>
    /// The cart lines the import puts on the order, in cart number and sequence order (SD-BR-603 sequence = order the lines were
    /// added), and the ones it skips: lines of another user never come in (SD-BR-601); a line whose item no longer exists or is not
    /// in use is skipped with its reason and stays in the cart.
    /// </summary>
    /// <param name="validFlags">bc_item.valid_flag by item id of the items that exist.</param>
    public static (IReadOnlyList<SalesOrderCartItem> Lines, IReadOnlyList<SalesOrderCartSkip> Skipped) Pick(
        IEnumerable<SalesOrderCartItem> cart, long appUserId, int? cartNo, IReadOnlyDictionary<long, string?> validFlags)
    {
        ArgumentNullException.ThrowIfNull(cart);
        ArgumentNullException.ThrowIfNull(validFlags);
        var lines = new List<SalesOrderCartItem>();
        var skipped = new List<SalesOrderCartSkip>();
        foreach (var item in cart.Where(c => c.AppUserId == appUserId && (cartNo is null || c.CartNo == cartNo)).OrderBy(c => c.CartNo).ThenBy(c => c.Seq))
        {
            if (item.ItemId is not { } itemId || !validFlags.TryGetValue(itemId, out var validFlag))
            {
                skipped.Add(new SalesOrderCartSkip(item, SalesOrderLineFile.NotFoundReason));
            }
            else if (validFlag == Item.ValidFlagNo)
            {
                skipped.Add(new SalesOrderCartSkip(item, SalesOrderLineFile.NotInUseReason));
            }
            else
            {
                lines.Add(item);
            }
        }
        return (lines, skipped);
    }

    /// <summary>
    /// SD-BR-011: the cart lines a save deletes — those named by the new lines of the request. A saved line (with an id) was already
    /// taken by an earlier save, so its cart link is ignored. Each cart line counts once.
    /// </summary>
    public static IReadOnlyList<long> ItemsToClear(IEnumerable<(long? LineId, long? CartItemId)> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return [.. lines.Where(l => l.LineId is null).Select(l => l.CartItemId).OfType<long>().Distinct()];
    }
}
