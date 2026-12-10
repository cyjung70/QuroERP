using QuroErp.Contracts.Bc.Tax;
using QuroErp.Contracts.Common;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.Tax;

/// <summary>Tax code API client (api/bc/tax-codes, BC-UC-028): the tax code screen and the choice lists of other screens.</summary>
public sealed class TaxCodeApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The tax codes in use, in code order, with names in <paramref name="lang"/>.</summary>
    public async Task<IReadOnlyList<TaxCodeDto>> InUseAsync(string lang, CancellationToken cancellationToken)
    {
        var uri = $"{TaxCodeRoutes.Base}?lang={Uri.EscapeDataString(lang)}&useYn=true";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Every tax code in code order, in use or not, with names in <paramref name="lang"/>.</summary>
    public async Task<IReadOnlyList<TaxCodeDto>> SearchAsync(string lang, CancellationToken cancellationToken)
    {
        var uri = $"{TaxCodeRoutes.Base}?lang={Uri.EscapeDataString(lang)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Saves the grid changes in one transaction and returns every tax code after the save.</summary>
    /// <exception cref="ApiProblemException">
    /// 422 BC-E-501, BC-E-502, BC-E-503, BC-E-504 or BC-E-404 naming the row's tax code, BC-E-405; 409 BC-E-505, BC-E-506 naming
    /// the tax code, or Common-E-004.
    /// </exception>
    public async Task<IReadOnlyList<TaxCodeDto>> SaveAsync(
        BatchRequest<TaxCodeSaveRow, TaxCodeKey> request, string lang, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{TaxCodeRoutes.Batch}?lang={Uri.EscapeDataString(lang)}")
        {
            Content = JsonContent.Create(request),
        };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    private static async Task<IReadOnlyList<TaxCodeDto>> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<List<TaxCodeDto>>(cancellationToken)
        ?? throw new InvalidOperationException("Tax code API returned an empty body.");
}
