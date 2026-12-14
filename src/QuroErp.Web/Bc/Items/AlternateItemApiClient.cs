using QuroErp.Contracts.Bc.Items;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.Items;

/// <summary>Alternate item API client (api/bc/alternate-items, BC-UC-012) with the group lookup (api/bc/alternate-item-groups).</summary>
public sealed class AlternateItemApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The group and its items in item code order.</summary>
    /// <exception cref="ApiProblemException">422 MM-E-802 without a group code, 404 Common-E-006 for an unknown group.</exception>
    public async Task<AlternateItemGroupDto> GetAsync(string groupCode, CancellationToken cancellationToken)
    {
        var uri = $"{AlternateItemRoutes.Base}?groupCode={Uri.EscapeDataString(groupCode)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<AlternateItemGroupDto>(cancellationToken)
            ?? throw new InvalidOperationException("Alternate item API returned an empty body.");
    }

    /// <summary>Saves the changed rows in one transaction (MM-BR-811, MM-BR-813) and returns the group as saved.</summary>
    /// <exception cref="ApiProblemException">
    /// 422 MM-E-802, MM-E-812 with the row's item code; 409 MM-E-812 (item code, other group code) for a move that is not
    /// confirmed (MM-BR-812), Common-E-004 for a stale screen; 404 Common-E-006; 403 for users without Full Access.
    /// </exception>
    public async Task<AlternateItemGroupDto> SaveAsync(SaveAlternateItemsRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{AlternateItemRoutes.Base}/{AlternateItemRoutes.Batch}")
        {
            Content = JsonContent.Create(request),
        };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<AlternateItemGroupDto>(cancellationToken)
            ?? throw new InvalidOperationException("Alternate item API returned an empty body.");
    }

    /// <summary>Groups whose code or name contains the keyword, in code order (the group lookup dialog).</summary>
    public async Task<IReadOnlyList<AlternateItemGroupRowDto>> LookupGroupsAsync(string? keyword, CancellationToken cancellationToken)
    {
        var uri = string.IsNullOrEmpty(keyword)
            ? AlternateItemGroupRoutes.Base
            : $"{AlternateItemGroupRoutes.Base}?keyword={Uri.EscapeDataString(keyword)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<AlternateItemGroupRowDto>>(cancellationToken)
            ?? throw new InvalidOperationException("Alternate item group API returned an empty body.");
    }
}
