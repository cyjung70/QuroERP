using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Bc.Carts;
using QuroErp.Contracts.Bc.Carts;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Bc.Carts;

/// <summary>
/// /api/bc/carts (BC-UC-017). The cart is the signed-in user's, taken from the token and never from the route or body (SD-BR-601), so
/// only a signed-in user calls it. The cart menu reads the summary; adding and emptying need Full Access on it. The lines are read with
/// the cart contents menu (BC-UC-020, BC-BR-214).
/// </summary>
[ApiController, Route(CartRoutes.Base), Authorize(Policy = AuthenticationSetup.UserPolicy)]
public sealed class CartController(CartService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.Cart;
    private const string DetailScreen = ScreenPolicy.Prefix + ScreenPaths.CartDetail;

    /// <summary>200 with my lines of the cart number, or of every cart number on the route without one, in the order of SD-BR-605 (BC-UC-020).
    /// 403 Common-E-007 without the cart contents menu.</summary>
    [HttpGet(CartRoutes.Items), HttpGet(CartRoutes.AllItems), Authorize(Policy = DetailScreen)]
    public Task<IReadOnlyList<CartItemDto>> GetItems(int? cartNo, CancellationToken cancellationToken) =>
        service.ListItemsAsync(User.GetAppUserId(), cartNo, cancellationToken);

    /// <summary>200 with the total quantity and line count of my cart. 422 Common-E-002 for a cart number that is not a CART_NO code.</summary>
    [HttpGet(CartRoutes.Summary), Authorize(Policy = Screen)]
    public Task<CartSummaryDto> Summary(int cartNo, CancellationToken cancellationToken) =>
        service.GetSummaryAsync(User.GetAppUserId(), cartNo, cancellationToken);

    /// <summary>200 with my cart after the new line (SD-BR-602, SD-BR-603). 422 SD-E-602, Common-E-002.</summary>
    [HttpPost(CartRoutes.Items), Authorize(Policy = Screen)]
    public Task<CartSummaryDto> Add(int cartNo, AddCartItemRequest request, CancellationToken cancellationToken) =>
        service.AddAsync(User.GetAppUserId(), cartNo, request, User.Identity!.Name!, cancellationToken);

    /// <summary>204. Deletes every line of my cart of this number (SD-BR-604). 422 Common-E-002.</summary>
    [HttpDelete(CartRoutes.Items), Authorize(Policy = Screen)]
    public async Task<IActionResult> Clear(int cartNo, CancellationToken cancellationToken)
    {
        await service.ClearAsync(User.GetAppUserId(), cartNo, cancellationToken);
        return NoContent();
    }
}
