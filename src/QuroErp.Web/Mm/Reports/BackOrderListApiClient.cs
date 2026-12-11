using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Mm.Reports;

/// <summary>Back order list API client (api/mm/back-order-list, MM-UC-007).</summary>
public sealed class BackOrderListApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The orders waiting for the items of the goods receipt, by item, customer and order (MM-BR-151).</summary>
    /// <exception cref="ApiProblemException">400 Common-E-005 without a goods receipt number.</exception>
    public async Task<IReadOnlyList<BackOrderRowDto>> ListAsync(string grNo, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens,
            new HttpRequestMessage(HttpMethod.Get, $"{BackOrderListRoutes.List}?grNo={Uri.EscapeDataString(grNo)}"),
            cancellationToken);
        return (await response.Content.ReadFromJsonAsync<List<BackOrderRowDto>>(cancellationToken))!;
    }
}
