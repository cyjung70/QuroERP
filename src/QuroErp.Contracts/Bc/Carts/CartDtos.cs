namespace QuroErp.Contracts.Bc.Carts;

/// <summary>Cart content routes (BC-UC-020). The cart is always the signed-in user's (SD-BR-601).</summary>
public static class CartRoutes
{
    public const string Base = "api/bc/carts";

    /// <summary>The lines of one cart number.</summary>
    public const string Items = Base + "/{cartNo:int}/items";

    /// <summary>The lines of every cart number.</summary>
    public const string AllItems = Base + "/items";

    /// <summary>The path of the lines of one cart number, or of every cart number when null.</summary>
    public static string ItemsOf(int? cartNo) => cartNo is { } no ? $"{Base}/{no}/items" : AllItems;
}

/// <summary>
/// A line of my cart (SD-BR-605): RowNo is the line number on the screen (1, 2, … in the order of the list), Seq the line's
/// sequence in its cart. ItemCd and ItemName are null when the item no longer exists.
/// </summary>
public sealed record CartItemDto(int RowNo, int CartNo, int Seq, long? ItemId, string? ItemCd, string? ItemName, decimal Qty);
