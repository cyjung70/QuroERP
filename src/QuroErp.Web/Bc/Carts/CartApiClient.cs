using QuroErp.Contracts.Bc.Carts;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.Carts;

/// <summary>Cart API client (api/bc/carts, BC-UC-017, BC-UC-020). The cart is always the signed-in user's (SD-BR-601).</summary>
public sealed class CartApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The total quantity of my cart of this number.</summary>
    /// <exception cref="ApiProblemException">422 Common-E-002 for a cart number that is not a CART_NO code.</exception>
    public async Task<CartSummaryDto> GetSummaryAsync(int cartNo, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, CartRoutes.SummaryOf(cartNo)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<CartSummaryDto>(cancellationToken))!;
    }

    /// <summary>Adds a line and returns the cart after it (SD-BR-602, SD-BR-603).</summary>
    /// <exception cref="ApiProblemException">422 SD-E-602 or Common-E-002; 403 without Full Access on the cart menu.</exception>
    public async Task<CartSummaryDto> AddAsync(int cartNo, AddCartItemRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, CartRoutes.ItemsOf(cartNo)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return (await response.Content.ReadFromJsonAsync<CartSummaryDto>(cancellationToken))!;
    }

    /// <summary>Empties my cart of this number (SD-BR-604).</summary>
    public async Task ClearAsync(int cartNo, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Delete, CartRoutes.ItemsOf(cartNo)), cancellationToken);
    }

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
