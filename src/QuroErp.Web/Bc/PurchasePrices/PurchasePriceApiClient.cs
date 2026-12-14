using QuroErp.Contracts.Bc.PurchasePrices;
using QuroErp.Contracts.Common;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.PurchasePrices;

/// <summary>
/// Purchase price API client (api/bc/purchase-prices, BC-UC-015), used by the purchase price screen and read by documents that
/// price items for a vendor.
/// </summary>
public sealed class PurchasePriceApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The prices of a vendor price group by item id; empty when the group has none.</summary>
    public async Task<IReadOnlyDictionary<long, decimal>> GroupAsync(string vendorPrice, CancellationToken cancellationToken)
    {
        var rows = await SearchAsync(vendorPrice, cancellationToken);
        return rows.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.First().PurchasePrc);
    }

    /// <summary>The price group's rows in item code order, with the item standard purchase price (MM-BR-901, MM-BR-905).</summary>
    /// <exception cref="ApiProblemException">422 Common-E-005 without a group, MM-E-901 for a group longer than 100 characters.</exception>
    public async Task<IReadOnlyList<PurchasePriceDto>> SearchAsync(string vendorPrice, CancellationToken cancellationToken)
    {
        var uri = $"{PurchasePriceRoutes.Base}?vendorPrice={Uri.EscapeDataString(vendorPrice)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Saves the changed rows in one transaction (MM-BR-904) and returns the group's rows as saved.</summary>
    /// <exception cref="ApiProblemException">
    /// 422 MM-E-901, MM-E-902, MM-E-903 or BC-E-423 with the row's item code; 409 Common-E-004; 403 for users without Full Access.
    /// </exception>
    public async Task<IReadOnlyList<PurchasePriceDto>> SaveAsync(
        string vendorPrice, BatchRequest<PurchasePriceRowRequest, PurchasePriceDeleteRequest> request, CancellationToken cancellationToken)
    {
        var uri = $"{PurchasePriceRoutes.Base}/{PurchasePriceRoutes.Batch}?vendorPrice={Uri.EscapeDataString(vendorPrice)}";
        using var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    private static async Task<IReadOnlyList<PurchasePriceDto>> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<List<PurchasePriceDto>>(cancellationToken)
            ?? throw new InvalidOperationException("Purchase price API returned an empty body.");
}
