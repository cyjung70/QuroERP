using QuroErp.Domain.Bc.Items;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Bc.Carts;

/// <summary>An item of the item group a cart add names, as the add check sees it (SD-BR-602).</summary>
public sealed record CartCandidate(long Id, string ItemCd, string? Plating, string? ValidFlag);

/// <summary>Cart lines of the signed-in user (BC-UC-017, SD-BR-601~604).</summary>
public static class CartRules
{
    /// <summary>
    /// SD-BR-602: the quantity is not over 0, or the item group has no item in use with plating R or none. Arg: the item group code
    /// as sent (empty when there is none).
    /// </summary>
    public const string InvalidAddCode = "SD-E-602";

    /// <summary>The cart number code group (sys_code_major CART_NO); a cart number is one of its minor codes in use (SD-BR-601).</summary>
    public const string CartNoMajorCode = "CART_NO";

    /// <summary>SD-BR-602: the quantity of an add is over 0.</summary>
    /// <param name="itemGroupCd">The item group code as sent, for the message.</param>
    /// <exception cref="DomainException">SD-E-602 with the item group code.</exception>
    public static decimal EnsureQty(string? itemGroupCd, decimal? qty) =>
        qty is > 0 and { } valid ? valid : throw new DomainException(InvalidAddCode, itemGroupCd ?? string.Empty);

    /// <summary>
    /// The item an add puts in the cart (SD-BR-602, MM-BR-808): the first by item code of the group's items in use whose plating is
    /// R or empty.
    /// </summary>
    /// <param name="itemGroupCd">The item group code as sent, for the message.</param>
    /// <param name="groupItems">The stored items of the item group.</param>
    /// <exception cref="DomainException">SD-E-602 with the item group code.</exception>
    public static CartCandidate PickItem(string? itemGroupCd, IEnumerable<CartCandidate> groupItems) =>
        groupItems
            .Where(i => (string.IsNullOrEmpty(i.Plating) || i.Plating == Item.DefaultPlating) && i.ValidFlag != Item.ValidFlagNo)
            .OrderBy(i => i.ItemCd, StringComparer.Ordinal)
            .FirstOrDefault()
            ?? throw new DomainException(InvalidAddCode, itemGroupCd ?? string.Empty);

    /// <summary>The trimmed, upper-cased item group code; null when blank (MM-BR-808 keeps item codes upper-case).</summary>
    public static string? NormalizeItemGroupCd(string? itemGroupCd) =>
        string.IsNullOrWhiteSpace(itemGroupCd) ? null : itemGroupCd.Trim().ToUpperInvariant();

    /// <summary>
    /// SD-BR-603: every add is a new line; its sequence is the cart's highest sequence + 1, read while the cart is locked.
    /// </summary>
    /// <param name="maxSeq">The highest sequence of the user's cart, or null for an empty cart.</param>
    public static int NextSeq(int? maxSeq) => (maxSeq ?? 0) + 1;
}
