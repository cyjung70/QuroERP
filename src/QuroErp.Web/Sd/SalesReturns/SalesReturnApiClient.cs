using System.Globalization;
using QuroErp.Contracts.Sd.SalesReturns;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Sd.SalesReturns;

/// <summary>Sales return API client (api/sd/sales-returns) for the sales return screen (SD-UC-052).</summary>
public sealed class SalesReturnApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Returns, newest first (at most <see cref="SalesReturnRoutes.MaxListSize"/>). Every condition is optional.</summary>
    public async Task<IReadOnlyList<SalesReturnSummaryDto>> SearchAsync(SalesReturnSearchQuery query, CancellationToken cancellationToken)
    {
        var parts = new List<string>();
        if (query.CustomerId is { } customerId)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"customerId={customerId}"));
        }
        if (query.From is { } from)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"from={from:yyyy-MM-dd}"));
        }
        if (query.To is { } to)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"to={to:yyyy-MM-dd}"));
        }
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            parts.Add("status=" + Uri.EscapeDataString(query.Status.Trim()));
        }
        var uri = parts.Count == 0 ? SalesReturnRoutes.Base : SalesReturnRoutes.Base + "?" + string.Join('&', parts);
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<SalesReturnSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>The return with exactly this number among the newest returns, or null (the list API has no number filter).</summary>
    public async Task<SalesReturnDto?> FindByNoAsync(string returnNo, CancellationToken cancellationToken)
    {
        var number = returnNo.Trim();
        var row = (await SearchAsync(new SalesReturnSearchQuery(), cancellationToken))
            .FirstOrDefault(r => string.Equals(r.ReturnNo, number, StringComparison.OrdinalIgnoreCase));
        return row is null ? null : await GetAsync(row.SalesReturnId, cancellationToken);
    }

    /// <summary>One return with its lines and Credit Memo.</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006.</exception>
    public async Task<SalesReturnDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        var uri = string.Create(CultureInfo.InvariantCulture, $"{SalesReturnRoutes.Base}/{id}");
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>The stock item lines of the shipment with their returnable and unbilled qty (SD-BR-553, SD-BR-556).</summary>
    /// <exception cref="ApiProblemException">422 SD-E-551 when the shipment can't be returned.</exception>
    public async Task<IReadOnlyList<SalesReturnableLineDto>> ReturnableLinesAsync(long shipmentId, CancellationToken cancellationToken)
    {
        var uri = string.Create(CultureInfo.InvariantCulture,
            $"{SalesReturnRoutes.Base}/{SalesReturnRoutes.ReturnableLines}?shipmentId={shipmentId}");
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<SalesReturnableLineDto>>(cancellationToken) ?? [];
    }

    /// <summary>Saves a new return; the Credit Memo is null when nothing was billed (SD-BR-556, SD-BR-557).</summary>
    /// <exception cref="ApiProblemException">422 SD-E-551, 553, 554, the lot checks, MM-E-002; 403 without write access.</exception>
    public async Task<SalesReturnCreatedDto> CreateAsync(SaveSalesReturnRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, SalesReturnRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SalesReturnCreatedDto>(cancellationToken)
            ?? throw new InvalidOperationException("The sales return API returned no return.");
    }

    /// <summary>Voids the return and its Credit Memo (SD-BR-559). UpdatedAt is the value read.</summary>
    /// <exception cref="ApiProblemException">409 SD-E-559 when the Credit Memo is applied; 409 Common-E-004; 422 SD-E-559, MM-E-002.</exception>
    public async Task<SalesReturnDto> VoidAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var uri = string.Create(CultureInfo.InvariantCulture, $"{SalesReturnRoutes.Base}/{id}/{SalesReturnRoutes.Void}");
        using var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(new VoidSalesReturnRequest(updatedAt)) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    private static async Task<SalesReturnDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<SalesReturnDto>(cancellationToken)
        ?? throw new InvalidOperationException("The sales return API returned no return.");
}
