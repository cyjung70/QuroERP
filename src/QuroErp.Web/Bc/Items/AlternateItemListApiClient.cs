using QuroErp.Contracts.Bc.Items;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.Items;

/// <summary>Alternate item list API client (api/bc/alternate-item-groups/{id}/item-groups, BC-UC-021).</summary>
public sealed class AlternateItemListApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The item groups of the alternate item group other than the given one, with R and G price and stock (SD-BR-608).</summary>
    public async Task<IReadOnlyList<AlternateItemListRowDto>> GetAsync(
        long alternateItemGroupId, string? excludeItemGroup, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, AlternateItemListRoutes.For(alternateItemGroupId, excludeItemGroup));
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<AlternateItemListRowDto>>(cancellationToken)
            ?? throw new InvalidOperationException("Alternate item list API returned an empty body.");
    }
}
