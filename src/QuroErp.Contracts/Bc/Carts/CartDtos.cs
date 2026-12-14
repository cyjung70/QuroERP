namespace QuroErp.Contracts.Bc.Carts;

/// <summary>Cart API routes (BC-UC-017, BC-UC-020). The cart is always the signed-in user's (SD-BR-601).</summary>
public static class CartRoutes
{
    public const string Base = "api/bc/carts";
    public const string Summary = "{cartNo:int}/summary";
    /// <summary>The lines of one cart number: GET reads them (BC-UC-020), POST adds one and DELETE empties the cart (BC-UC-017).</summary>
    public const string Items = "{cartNo:int}/items";

    /// <summary>GET: the lines of every cart number (BC-UC-020).</summary>
    public const string AllItems = "items";

    public static string SummaryOf(int cartNo) => $"{Base}/{cartNo}/summary";

    /// <summary>The path of the lines of one cart number, or of every cart number when null.</summary>
    public static string ItemsOf(int? cartNo) => cartNo is { } no ? $"{Base}/{no}/items" : $"{Base}/{AllItems}";
}

/// <summary>The signed-in user's cart: its total quantity and its number of lines.</summary>
public sealed record CartSummaryDto(int CartNo, decimal TotalQty, int LineCount);

/// <summary>One add (SD-BR-602): the item group whose item goes in, and the quantity.</summary>
public sealed record AddCartItemRequest(string? ItemGroupCd, decimal? Qty);

/// <summary>
/// A line of my cart (SD-BR-605): RowNo is the line number on the screen (1, 2, … in the order of the list), Seq the line's
/// sequence in its cart. ItemCd and ItemName are null when the item no longer exists.
/// </summary>
public sealed record CartItemDto(int RowNo, int CartNo, int Seq, long? ItemId, string? ItemCd, string? ItemName, decimal Qty);
