using System.Globalization;
using QuroErp.Contracts.Sd.Catalog;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Sd.Catalog;

/// <summary>Item catalog API client (api/sd/item-catalog, SD-UC-028).</summary>
public sealed class ItemCatalogApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>One page of item group cards, 18 per page, with the page list (SD-BR-606, SD-BR-607).</summary>
    public async Task<ItemCatalogPageDto> GetAsync(ItemCatalogQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<ItemCatalogPageDto>(cancellationToken))!;
    }

    private static string Uri(ItemCatalogQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "itemClass", query.ItemClass);
        Add(parameters, "itemCd", query.ItemCd);
        Add(parameters, "itemNm", query.ItemNm);
        Add(parameters, "cvalidFlag", query.CvalidFlag);
        Add(parameters, "page", query.Page?.ToString(CultureInfo.InvariantCulture));
        return parameters.Count == 0 ? ItemCatalogRoutes.Base : $"{ItemCatalogRoutes.Base}?{string.Join('&', parameters)}";
    }

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={System.Uri.EscapeDataString(value.Trim())}");
        }
    }
}
