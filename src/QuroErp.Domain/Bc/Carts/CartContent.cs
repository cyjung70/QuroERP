namespace QuroErp.Domain.Bc.Carts;

/// <summary>A cart line as stored, with its item's code and name (null when the item no longer exists).</summary>
public sealed record CartLine(long AppUserId, int CartNo, int Seq, long? ItemId, string? ItemCd, string? ItemName, decimal Qty);

/// <summary>A cart line as the cart content shows it: its line number on the screen and the stored line.</summary>
public sealed record CartContentRow(int RowNo, CartLine Line);

/// <summary>Cart content rules (BC-UC-020): my own cart only (SD-BR-601), by cart number or every cart, in a fixed order (SD-BR-605).</summary>
public static class CartContent
{
    /// <summary>
    /// The lines the user sees: only the user's own (SD-BR-601), of one cart number or of every cart number when cartNo is null,
    /// ordered by cart number, item code (a line without an item last) and sequence, numbered from 1 (SD-BR-605).
    /// </summary>
    public static IReadOnlyList<CartContentRow> Rows(IEnumerable<CartLine> lines, long appUserId, int? cartNo) =>
        [.. lines
            .Where(l => l.AppUserId == appUserId && (cartNo is null || l.CartNo == cartNo))
            .OrderBy(l => l.CartNo)
            .ThenBy(l => l.ItemCd is null)
            .ThenBy(l => l.ItemCd, StringComparer.Ordinal)
            .ThenBy(l => l.Seq)
            .Select((l, i) => new CartContentRow(i + 1, l))];
}
