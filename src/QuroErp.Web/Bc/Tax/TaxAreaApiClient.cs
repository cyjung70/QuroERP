using System.Globalization;
using QuroErp.Contracts.Bc.Tax;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.Tax;

/// <summary>US tax area API client (api/bc/tax-areas, BC-UC-029): the tax area screen and the tax area choice of the tax code screen.</summary>
public sealed class TaxAreaApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Every area in code order (at most <see cref="TaxAreaRoutes.MaxListSize"/>) with the rate valid today: the tax code screen's choice.</summary>
    public Task<IReadOnlyList<TaxAreaSummaryDto>> SearchAsync(CancellationToken cancellationToken) =>
        SearchAsync(new TaxAreaSearchQuery(null, null), cancellationToken);

    /// <summary>Areas whose code or name contains the keyword, in the state when given, in code order with the rate valid today.</summary>
    public async Task<IReadOnlyList<TaxAreaSummaryDto>> SearchAsync(TaxAreaSearchQuery query, CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        Add(parameters, "keyword", query.Keyword?.Trim());
        Add(parameters, "stateCode", query.StateCode?.Trim());
        var uri = parameters.Count == 0 ? TaxAreaRoutes.Base : $"{TaxAreaRoutes.Base}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<TaxAreaSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>The area with its rate lines in start date order.</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006 when the area is gone.</exception>
    public async Task<TaxAreaDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, AreaUri(id)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 BC-E-511, BC-E-512, Common-E-002; 403 without Full Access (BC-BR-507).</exception>
    public async Task<TaxAreaDto> CreateAsync(SaveTaxAreaRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, TaxAreaRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>The sent lines replace the stored ones (lines left out are deleted).</summary>
    /// <exception cref="ApiProblemException">422 as for create; 409 Common-E-004 when the area changed since it was read.</exception>
    public async Task<TaxAreaDto> UpdateAsync(long id, SaveTaxAreaRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, AreaUri(id)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">409 BC-E-511 when a tax code uses the area, Common-E-004 when it changed.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var uri = $"{AreaUri(id)}?updatedAt={Uri.EscapeDataString(updatedAt.ToString("O", CultureInfo.InvariantCulture))}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Delete, uri), cancellationToken);
    }

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    private static string AreaUri(long id) => $"{TaxAreaRoutes.Base}/{id.ToString(CultureInfo.InvariantCulture)}";

    private static async Task<TaxAreaDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<TaxAreaDto>(cancellationToken)
            ?? throw new InvalidOperationException("Tax area API returned an empty body.");
}
