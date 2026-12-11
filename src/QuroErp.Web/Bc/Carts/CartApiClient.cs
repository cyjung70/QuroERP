using QuroErp.Contracts.Bc.Carts;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.Carts;

/// <summary>Cart API client (api/bc/carts). The cart is always the signed-in user's (SD-BR-601).</summary>
public sealed class CartApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>My lines of the cart number, or of every cart number when null, in the order of SD-BR-605 (BC-UC-020).</summary>
    /// <exception cref="ApiProblemException">403 Common-E-007 without the cart contents menu.</exception>
    public async Task<IReadOnlyList<CartItemDto>> ItemsAsync(int? cartNo, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, CartRoutes.ItemsOf(cartNo)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<CartItemDto>>(cancellationToken)
            ?? throw new InvalidOperationException("Cart API returned an empty body.");
    }
}
