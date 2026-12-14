using System.Globalization;
using QuroErp.Contracts.Mm.PurchaseRequests;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Mm.PurchaseRequests;

/// <summary>Purchase request API client (api/mm/purchase-requests, MM-UC-031).</summary>
public sealed class PurchaseRequestApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Requests that match the conditions, newest first (at most <see cref="PurchaseRequestRoutes.MaxListSize"/>).</summary>
    public async Task<IReadOnlyList<PurchaseRequestSummaryDto>> SearchAsync(PurchaseRequestSearchQuery query, CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        Add(parameters, "requestNo", query.RequestNo?.Trim());
        Add(parameters, "requesterId", query.RequesterId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "status", query.Status?.Trim());
        var uri = parameters.Count == 0 ? PurchaseRequestRoutes.Base : $"{PurchaseRequestRoutes.Base}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<PurchaseRequestSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>The request with exactly this number, or null.</summary>
    public async Task<PurchaseRequestDto?> FindByNoAsync(string requestNo, CancellationToken cancellationToken)
    {
        var number = requestNo.Trim().ToUpperInvariant();
        var found = (await SearchAsync(new PurchaseRequestSearchQuery(number, null, null, null, null), cancellationToken))
            .FirstOrDefault(r => r.RequestNo == number);
        return found is null ? null : await GetAsync(found.Id, cancellationToken);
    }

    /// <exception cref="ApiProblemException">404 Common-E-006 when the request is gone.</exception>
    public async Task<PurchaseRequestDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, RequestUri(id)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Numbers the request and saves it as OP (MM-BR-551, MM-BR-552).</summary>
    /// <exception cref="ApiProblemException">422 MM-E-551, MM-E-710, BC-E-432, Common-E-005/006.</exception>
    public async Task<PurchaseRequestDto> CreateAsync(SavePurchaseRequestRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, PurchaseRequestRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">409 Common-E-004; 422 MM-E-551, MM-E-556 (MM-BR-556).</exception>
    public async Task<PurchaseRequestDto> UpdateAsync(long id, SavePurchaseRequestRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, RequestUri(id)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">409 Common-E-004; 422 MM-E-556 when it is closed or has an ordered line.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var uri = $"{RequestUri(id)}?updatedAt={Uri.EscapeDataString(updatedAt.ToString("O", CultureInfo.InvariantCulture))}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Delete, uri), cancellationToken);
    }

    /// <summary>OP or PO → CL (MM-BR-553).</summary>
    /// <exception cref="ApiProblemException">409 Common-E-004; 422 MM-E-556 when it is closed already.</exception>
    public Task<PurchaseRequestDto> CloseAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken) =>
        ActAsync(id, PurchaseRequestRoutes.Close, updatedAt, cancellationToken);

    /// <summary>CL → OP or PO by the ordered quantities (MM-BR-553).</summary>
    /// <exception cref="ApiProblemException">409 Common-E-004; 422 MM-E-556 when it is not closed.</exception>
    public Task<PurchaseRequestDto> ReopenAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken) =>
        ActAsync(id, PurchaseRequestRoutes.Reopen, updatedAt, cancellationToken);

    private async Task<PurchaseRequestDto> ActAsync(long id, string action, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{RequestUri(id)}/{action}")
        {
            Content = JsonContent.Create(new PurchaseRequestActionRequest(updatedAt)),
        };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    private static string RequestUri(long id) => $"{PurchaseRequestRoutes.Base}/{id.ToString(CultureInfo.InvariantCulture)}";

    private static async Task<PurchaseRequestDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<PurchaseRequestDto>(cancellationToken)
            ?? throw new InvalidOperationException("Purchase request API returned an empty body.");
}
