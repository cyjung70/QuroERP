using System.Globalization;
using QuroErp.Contracts.Bc.SetItems;
using QuroErp.Contracts.Common;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Bc.SetItems;

/// <summary>Set item composition and set item download API client (api/bc/set-items, BC-UC-013, BC-UC-018).</summary>
public sealed class SetItemApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The set and its components in sequence order.</summary>
    /// <exception cref="ApiProblemException">422 Common-E-005 without a code, SD-E-501 when the item is not a Kit or Set in use.</exception>
    public async Task<SetItemDto> GetAsync(string itemCd, CancellationToken cancellationToken)
    {
        var uri = $"{SetItemRoutes.Base}?itemCd={Uri.EscapeDataString(itemCd)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<SetItemDto>(cancellationToken)
            ?? throw new InvalidOperationException("Set item API returned an empty body.");
    }

    /// <summary>Saves the changed rows in one transaction (SD-BR-506) and returns the set as saved.</summary>
    /// <exception cref="ApiProblemException">
    /// 422 SD-E-501~504 or BC-E-423 with the row's item code; 409 Common-E-004; 403 for users without Full Access.
    /// </exception>
    public async Task<SetItemDto> SaveAsync(
        string itemCd, BatchRequest<SetComponentRowRequest, SetComponentDeleteRequest> request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{SetItemRoutes.Base}/{SetItemRoutes.Batch}?itemCd={Uri.EscapeDataString(itemCd)}")
        {
            Content = JsonContent.Create(request),
        };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SetItemDto>(cancellationToken)
            ?? throw new InvalidOperationException("Set item API returned an empty body.");
    }

    /// <summary>A page of the components of the Kits and Sets whose code starts with the query's (SD-BR-510).</summary>
    /// <exception cref="ApiProblemException">403 Common-E-007 without the set item download menu.</exception>
    public async Task<SetComponentListDto> SearchComponentsAsync(SetComponentSearchQuery query, CancellationToken cancellationToken)
    {
        var uri = $"{SetItemRoutes.Base}/{SetItemRoutes.Components}?page={query.Page.ToString(CultureInfo.InvariantCulture)}"
            + $"&size={query.Size.ToString(CultureInfo.InvariantCulture)}{Condition("&", query.ItemCd)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<SetComponentListDto>(cancellationToken)
            ?? throw new InvalidOperationException("Set item API returned an empty body.");
    }

    /// <summary>Every row of the set code condition as XLSX (SD-BR-510).</summary>
    /// <exception cref="ApiProblemException">403 Common-E-007 without the set item download menu.</exception>
    public async Task<DownloadedFile> ComponentsXlsxAsync(string? itemCd, CancellationToken cancellationToken)
    {
        var uri = $"{SetItemRoutes.Base}/{SetItemRoutes.ComponentsXlsx}{Condition("?", itemCd)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? SetItemRoutes.ComponentsXlsx : name);
    }

    private static string Condition(string separator, string? itemCd) =>
        string.IsNullOrWhiteSpace(itemCd) ? "" : $"{separator}itemCd={Uri.EscapeDataString(itemCd.Trim())}";
}
