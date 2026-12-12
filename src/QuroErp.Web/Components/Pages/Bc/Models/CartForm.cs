using QuroErp.Contracts.Bc.Carts;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>The cart the cart screen shows (BC-UC-017). CartNo is null until one is read.</summary>
public sealed class CartForm
{
    public int? CartNo { get; set; }

    public decimal? TotalQty { get; set; }

    public static CartForm From(CartSummaryDto summary) => new() { CartNo = summary.CartNo, TotalQty = summary.TotalQty };
}
