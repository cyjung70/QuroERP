namespace QuroErp.Domain.Mm.Inventory;

/// <summary>A movement whose moving average cost is computed again (MM-BR-413). ParentMovementId: the movement a reversal cancels.</summary>
public sealed record ReplayMovement(long Id, string MovType, decimal Qty, decimal Prc, decimal Amount, long? ParentMovementId);

/// <summary>The new price and amount of a replayed movement.</summary>
public sealed record ReplayedMovement(long Id, decimal Prc, decimal Amount);

/// <summary>The item's stock after the replay: what bc_item keeps (MM-BR-413).</summary>
public sealed record ReplayedItem(decimal OnHandQty, decimal StockValue, decimal MovingAverageCost);

/// <summary>
/// MM-BR-413: after a closing or its cancel, the moving average (MM-BR-005) of every later movement of an item is computed again from
/// a confirmed closing (qty and month average amount), in date and id order. Movements with a price of their own (receipts, price
/// differences, vendor returns, stock count increases) keep it; issues, stock count decreases and transfers take the moving average cost
/// at that point; a reversal mirrors its original when the original is replayed too.
/// </summary>
public static class CostReplay
{
    /// <summary>The start of a replay: the confirmed closing qty and amount, the cost value / qty, or the month price at 0 or less.</summary>
    public static ItemStock Start(long itemId, string itemCd, decimal qty, decimal amount, decimal price) =>
        new(itemId, itemCd, ItemStock.Inventory, qty, amount, qty > 0 ? amount / qty : price);

    /// <returns>Only the movements whose price or amount changed, and the item's stock at the end.</returns>
    public static (IReadOnlyList<ReplayedMovement> Changed, ReplayedItem Item) Run(ItemStock start, IEnumerable<ReplayMovement> movements)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(movements);
        var stock = start;
        var replayed = new Dictionary<long, ReplayedMovement>();
        var changed = new List<ReplayedMovement>();
        foreach (var m in movements)
        {
            decimal prc, amount;
            if (m.ParentMovementId is { } parent && replayed.TryGetValue(parent, out var original))
            {
                prc = original.Prc;
                amount = -original.Amount;
            }
            else if (m.ParentMovementId is not null || MovementType.IsAmountOnly(m.MovType) || MovementType.RecalculatesCost(m.MovType, m.Qty))
            {
                // Its own price, or the reversal of a movement of a closed month
                prc = m.Prc;
                amount = m.Amount;
            }
            else
            {
                prc = stock.MovingAverageCost;
                amount = m.Qty * prc;
            }
            stock.Apply(m.Qty, amount, prc, MovementType.RecalculatesCost(m.MovType, m.Qty));
            var result = new ReplayedMovement(m.Id, prc, amount);
            replayed[m.Id] = result;
            if (prc != m.Prc || amount != m.Amount)
            {
                changed.Add(result);
            }
        }
        return (changed, new ReplayedItem(stock.OnHandQty, stock.StockValue, stock.MovingAverageCost));
    }
}
