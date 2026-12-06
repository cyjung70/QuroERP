using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Bc.Carts;
using QuroErp.Contracts.Bc.Carts;

namespace QuroErp.Api.Bc.Carts;

/// <summary>
/// Cart content (BC-UC-020). The cart is the signed-in user's, taken from the token, never from the route or query (SD-BR-601), so
/// API clients without a user get 401. Read only.
/// </summary>
[ApiController, Authorize(Policy = AuthenticationSetup.UserPolicy)]
public sealed class CartController(CartService service) : ControllerBase
{
    /// <summary>200 with my lines of the cart number, or of every cart number on the route without one, in the order of SD-BR-605.</summary>
    [HttpGet(CartRoutes.Items), HttpGet(CartRoutes.AllItems)]
    public Task<IReadOnlyList<CartItemDto>> GetItems(int? cartNo, CancellationToken cancellationToken) =>
        service.ListItemsAsync(User.GetAppUserId(), cartNo, cancellationToken);
}
