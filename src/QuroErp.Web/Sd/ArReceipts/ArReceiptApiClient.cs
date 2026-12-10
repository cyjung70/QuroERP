using System.Globalization;
using QuroErp.Contracts.Sd.ArReceipts;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Sd.ArReceipts;

/// <summary>AR receipt API client (api/sd/ar-receipts, SD-UC-029).</summary>
public sealed class ArReceiptApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Receipts that match the conditions, newest first (at most <see cref="ArReceiptRoutes.MaxListSize"/>).</summary>
    public async Task<IReadOnlyList<ArReceiptSummaryDto>> SearchAsync(ArReceiptSearchQuery query, CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        Add(parameters, "clsArNo", query.ClsArNo?.Trim());
        Add(parameters, "customerId", query.CustomerId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var uri = parameters.Count == 0 ? ArReceiptRoutes.Base : $"{ArReceiptRoutes.Base}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<ArReceiptSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>The receipt with exactly this number, or null.</summary>
    public async Task<ArReceiptDto?> FindByNoAsync(string clsArNo, CancellationToken cancellationToken)
    {
        var number = clsArNo.Trim().ToUpperInvariant();
        var found = (await SearchAsync(new ArReceiptSearchQuery(number, null, null, null), cancellationToken))
            .FirstOrDefault(p => p.ClsArNo == number);
        return found is null ? null : await GetAsync(found.Id, cancellationToken);
    }

    /// <exception cref="ApiProblemException">404 Common-E-006 when the receipt is gone.</exception>
    public async Task<ArReceiptDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, ReceiptUri(id)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>
    /// The customer's sales invoices with a balance, in the currency when given (SD-BR-711, SD-BR-721). Invoices the receipt
    /// <paramref name="excludeReceiptId"/> already has are left out.
    /// </summary>
    public async Task<IReadOnlyList<OpenSalesInvoiceDto>> OpenInvoicesAsync(
        long customerId, string? currencyCode, long? excludeReceiptId, CancellationToken cancellationToken)
    {
        var parameters = new List<string> { $"customerId={customerId.ToString(CultureInfo.InvariantCulture)}" };
        Add(parameters, "currencyCode", currencyCode);
        Add(parameters, "excludeReceiptId", excludeReceiptId?.ToString(CultureInfo.InvariantCulture));
        var uri = $"{ArReceiptRoutes.Base}/{ArReceiptRoutes.OpenInvoices}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<OpenSalesInvoiceDto>>(cancellationToken) ?? [];
    }

    /// <exception cref="ApiProblemException">422 SD-E-702~708, 721.</exception>
    public async Task<ArReceiptDto> CreateAsync(SaveArReceiptRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, ArReceiptRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 as for create, SD-E-714; 409 Common-E-004.</exception>
    public async Task<ArReceiptDto> UpdateAsync(long id, SaveArReceiptRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, ReceiptUri(id)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">409 Common-E-004.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var uri = $"{ReceiptUri(id)}?updatedAt={Uri.EscapeDataString(updatedAt.ToString("O", CultureInfo.InvariantCulture))}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Delete, uri), cancellationToken);
    }

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    private static string ReceiptUri(long id) => $"{ArReceiptRoutes.Base}/{id.ToString(CultureInfo.InvariantCulture)}";

    private static async Task<ArReceiptDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<ArReceiptDto>(cancellationToken)
            ?? throw new InvalidOperationException("AR receipt API returned an empty body.");
}
