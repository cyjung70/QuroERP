namespace QuroErp.Contracts.Bc.Carts;

/// <summary>Cart API routes (BC-UC-017). The cart is always the signed-in user's (SD-BR-601).</summary>
public static class CartRoutes
{
    public const string Base = "api/bc/carts";
    public const string Summary = "{cartNo:int}/summary";
    public const string Items = "{cartNo:int}/items";

    public static string SummaryOf(int cartNo) => $"{Base}/{cartNo}/summary";

    public static string ItemsOf(int cartNo) => $"{Base}/{cartNo}/items";
}

/// <summary>The signed-in user's cart: its total quantity and its number of lines.</summary>
public sealed record CartSummaryDto(int CartNo, decimal TotalQty, int LineCount);

/// <summary>One add (SD-BR-602): the item group whose item goes in, and the quantity.</summary>
public sealed record AddCartItemRequest(string? ItemGroupCd, decimal? Qty);
