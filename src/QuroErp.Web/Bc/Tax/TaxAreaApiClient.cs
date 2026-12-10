using QuroErp.Contracts.Bc.Tax;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.Tax;

/// <summary>US tax area API client (api/bc/tax-areas, BC-UC-029), read only: the tax area choice of the tax code screen.</summary>
public sealed class TaxAreaApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Areas in code order (at most <see cref="TaxAreaRoutes.MaxListSize"/>) with the rate valid today.</summary>
    public async Task<IReadOnlyList<TaxAreaSummaryDto>> SearchAsync(CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, TaxAreaRoutes.Base), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<TaxAreaSummaryDto>>(cancellationToken)
            ?? throw new InvalidOperationException("Tax area API returned an empty body.");
    }
}
