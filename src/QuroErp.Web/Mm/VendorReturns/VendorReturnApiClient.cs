using System.Globalization;
using QuroErp.Contracts.Mm.VendorReturns;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Mm.VendorReturns;

/// <summary>Vendor return API client (api/mm/vendor-returns) for the vendor return screen (MM-UC-033).</summary>
public sealed class VendorReturnApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Returns, newest first (at most <see cref="VendorReturnRoutes.MaxListSize"/>). Every condition is optional.</summary>
    public async Task<IReadOnlyList<VendorReturnSummaryDto>> SearchAsync(VendorReturnSearchQuery query, CancellationToken cancellationToken)
    {
        var parts = new List<string>();
        if (query.VendorId is { } vendorId)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"vendorId={vendorId}"));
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
        var uri = parts.Count == 0 ? VendorReturnRoutes.Base : VendorReturnRoutes.Base + "?" + string.Join('&', parts);
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<VendorReturnSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>The return with exactly this number among the newest returns, or null (the list API has no number filter).</summary>
    public async Task<VendorReturnDto?> FindByNoAsync(string returnNo, CancellationToken cancellationToken)
    {
        var number = returnNo.Trim();
        var row = (await SearchAsync(new VendorReturnSearchQuery(), cancellationToken))
            .FirstOrDefault(r => string.Equals(r.ReturnNo, number, StringComparison.OrdinalIgnoreCase));
        return row is null ? null : await GetAsync(row.VendorReturnId, cancellationToken);
    }

    /// <summary>One return with its lines and Debit Memo.</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006.</exception>
    public async Task<VendorReturnDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        var uri = string.Create(CultureInfo.InvariantCulture, $"{VendorReturnRoutes.Base}/{id}");
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>The inventory item lines of the receipt with their returnable and uninvoiced qty (MM-BR-783, MM-BR-786).</summary>
    /// <exception cref="ApiProblemException">422 MM-E-781 when the receipt does not exist.</exception>
    public async Task<IReadOnlyList<ReturnableLineDto>> ReturnableLinesAsync(long goodsReceiptId, CancellationToken cancellationToken)
    {
        var uri = string.Create(CultureInfo.InvariantCulture,
            $"{VendorReturnRoutes.Base}/{VendorReturnRoutes.ReturnableLines}?goodsReceiptId={goodsReceiptId}");
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<ReturnableLineDto>>(cancellationToken) ?? [];
    }

    /// <summary>Saves a new return; the Debit Memo is null when nothing was invoiced (MM-BR-786, MM-BR-787).</summary>
    /// <exception cref="ApiProblemException">422 MM-E-781, 783, 784, the stock and lot checks, MM-E-002; 403 without write access.</exception>
    public async Task<VendorReturnCreatedDto> CreateAsync(SaveVendorReturnRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, VendorReturnRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<VendorReturnCreatedDto>(cancellationToken)
            ?? throw new InvalidOperationException("The vendor return API returned no return.");
    }

    /// <summary>Voids the return and its Debit Memo (MM-BR-789). UpdatedAt is the value read.</summary>
    /// <exception cref="ApiProblemException">409 MM-E-789 when a payment cleared the Debit Memo; 409 Common-E-004; 422 MM-E-789, MM-E-002.</exception>
    public async Task<VendorReturnDto> VoidAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var uri = string.Create(CultureInfo.InvariantCulture, $"{VendorReturnRoutes.Base}/{id}/{VendorReturnRoutes.Void}");
        using var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(new VoidVendorReturnRequest(updatedAt)) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    private static async Task<VendorReturnDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<VendorReturnDto>(cancellationToken)
        ?? throw new InvalidOperationException("The vendor return API returned no return.");
}
