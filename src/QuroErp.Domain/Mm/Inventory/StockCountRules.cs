using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Mm.Inventory;

/// <summary>The book, count and difference of one stock count line (MM-BR-302, MM-BR-303). Prc is the moving average cost.</summary>
public sealed record StockCountAmounts(decimal OldQty, decimal OldAmt, decimal NewQty, decimal NewAmt, decimal DifQty, decimal DifAmt, decimal Prc);

/// <summary>Rules of a stock count document (MM stock-count.md MM-BR-301~308; lot.md MM-BR-358).</summary>
public static class StockCountRules
{
    /// <summary>A count qty below zero. Args: line number, item code.</summary>
    public const string NegativeQtyCode = "MM-E-305";

    /// <summary>
    /// A line item that is not in the item master or holds no stock of its own (a service, or a Kit, whose components are
    /// counted). Args: line number, item code (the asked id when there is no such item).
    /// </summary>
    public const string ItemCode = "MM-E-306";

    /// <summary>A change of the lines, the date or the warehouse of a saved count. Arg: count number.</summary>
    public const string SavedCode = "MM-E-307";

    /// <summary>Two lines of one count with the same item + Location + Lot. Args: line number of the second, item code.</summary>
    public const string DuplicateKeyCode = "MM-E-358";

    /// <summary>
    /// MM-BR-306, MM-BR-008: a count line takes an item with stock of its own. A service holds none and a Kit's components are
    /// counted instead (MM-BR-007); a Set counts its own stock.
    /// </summary>
    public static bool IsCountable(string? itemType) => itemType is not (ItemStock.Service or ItemStock.Kit);

    /// <summary>MM-BR-305, MM-BR-306: the item exists and is countable, and the count qty is zero or more.</summary>
    /// <param name="itemCd">The item code, null when no item has the asked id.</param>
    /// <exception cref="DomainException">MM-E-306 with the line number and the item code (or id); MM-E-305 with the line number and item code.</exception>
    public static void EnsureLine(int lineNo, long itemId, string? itemCd, string? itemType, decimal newQty)
    {
        if (itemCd is null || !IsCountable(itemType))
        {
            throw new DomainException(ItemCode, lineNo, itemCd ?? itemId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        if (newQty < 0)
        {
            throw new DomainException(NegativeQtyCode, lineNo, itemCd);
        }
    }

    /// <summary>MM-BR-358: one line per item + Location + Lot in a count.</summary>
    /// <exception cref="DomainException">MM-E-358 with the second line's number and its item code.</exception>
    public static void EnsureKeysOnce(IEnumerable<(int LineNo, string ItemCd, long ItemId, long LocationId, long LotId)> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var seen = new HashSet<(long, long, long)>();
        foreach (var line in lines)
        {
            if (!seen.Add((line.ItemId, line.LocationId, line.LotId)))
            {
                throw new DomainException(DuplicateKeyCode, line.LineNo, line.ItemCd);
            }
        }
    }

    /// <summary>
    /// MM-BR-303: difference qty = count − book; difference amount = the difference × the moving average cost, rounded half up to
    /// the base currency's decimals; count amount = book amount + difference amount.
    /// </summary>
    public static StockCountAmounts Amounts(decimal oldQty, decimal oldAmt, decimal newQty, decimal movingAverageCost, int baseCurrencyDecimals)
    {
        var difQty = newQty - oldQty;
        var difAmt = Rounding.Round(difQty * movingAverageCost, baseCurrencyDecimals, RoundingMode.HalfUp);
        return new StockCountAmounts(oldQty, oldAmt, newQty, oldAmt + difAmt, difQty, difAmt, movingAverageCost);
    }

    /// <summary>MM-BR-304: a line without a difference is saved but moves no stock.</summary>
    public static bool Moves(StockCountAmounts amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        return amounts.DifQty != 0;
    }

    /// <summary>MM-BR-307: a saved count keeps its lines, date and warehouse; only its remarks change.</summary>
    /// <exception cref="DomainException">MM-E-307 with the count number.</exception>
    public static void EnsureUnchanged(bool unchanged, string ctNo)
    {
        if (!unchanged)
        {
            throw new DomainException(SavedCode, ctNo);
        }
    }
}
