using QuroErp.Contracts.Bc.Items;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.Items;

/// <summary>Alternate item group API client (api/bc/alternate-item-groups, BC-UC-019).</summary>
public sealed class AlternateItemGroupApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The groups of the item class in code order (MM-BR-810).</summary>
    /// <exception cref="ApiProblemException">422 Common-E-002 for an unknown item class.</exception>
    public async Task<IReadOnlyList<AlternateItemGroupRowDto>> SearchAsync(string itemClass, CancellationToken cancellationToken)
    {
        var uri = $"{AlternateItemGroupRoutes.Base}?itemClass={Uri.EscapeDataString(itemClass)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Saves the changed rows in one transaction (MM-BR-813) and returns the item class's groups as saved.</summary>
    /// <exception cref="ApiProblemException">
    /// 422 MM-E-810 with the row's code, MM-E-802, Common-E-002; 409 MM-E-814 with the code, Common-E-004; 403 without Full Access.
    /// </exception>
    public async Task<IReadOnlyList<AlternateItemGroupRowDto>> SaveAsync(SaveAlternateItemGroupsRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{AlternateItemGroupRoutes.Base}/{AlternateItemGroupRoutes.Batch}")
        {
            Content = JsonContent.Create(request),
        };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    private static async Task<IReadOnlyList<AlternateItemGroupRowDto>> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<List<AlternateItemGroupRowDto>>(cancellationToken)
            ?? throw new InvalidOperationException("Alternate item group API returned an empty body.");
}
