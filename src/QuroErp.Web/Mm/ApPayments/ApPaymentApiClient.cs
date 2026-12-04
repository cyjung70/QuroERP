using System.Globalization;
using QuroErp.Contracts.Mm.ApPayments;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Mm.ApPayments;

/// <summary>AP payment API client (api/mm/ap-payments, MM-UC-020).</summary>
public sealed class ApPaymentApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Payments that match the conditions, newest first (at most <see cref="ApPaymentRoutes.MaxListSize"/>).</summary>
    public async Task<IReadOnlyList<ApPaymentSummaryDto>> SearchAsync(ApPaymentSearchQuery query, CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        Add(parameters, "clsApNo", query.ClsApNo?.Trim());
        Add(parameters, "vendorId", query.VendorId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var uri = parameters.Count == 0 ? ApPaymentRoutes.Base : $"{ApPaymentRoutes.Base}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<ApPaymentSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>The payment with exactly this number, or null.</summary>
    public async Task<ApPaymentDto?> FindByNoAsync(string clsApNo, CancellationToken cancellationToken)
    {
        var number = clsApNo.Trim().ToUpperInvariant();
        var found = (await SearchAsync(new ApPaymentSearchQuery(number, null, null, null), cancellationToken))
            .FirstOrDefault(p => p.ClsApNo == number);
        return found is null ? null : await GetAsync(found.Id, cancellationToken);
    }

    /// <exception cref="ApiProblemException">404 Common-E-006 when the payment is gone.</exception>
    public async Task<ApPaymentDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, PaymentUri(id)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>
    /// The vendor's supplier invoices and Debit Memos with a balance, in the currency when given (MM-BR-961). Invoices the
    /// payment <paramref name="excludePaymentId"/> already has are left out.
    /// </summary>
    public async Task<IReadOnlyList<OpenSupplierInvoiceDto>> OpenInvoicesAsync(
        long vendorId, string? currencyCode, long? excludePaymentId, CancellationToken cancellationToken)
    {
        var parameters = new List<string> { $"vendorId={vendorId.ToString(CultureInfo.InvariantCulture)}" };
        Add(parameters, "currencyCode", currencyCode);
        Add(parameters, "excludePaymentId", excludePaymentId?.ToString(CultureInfo.InvariantCulture));
        var uri = $"{ApPaymentRoutes.Base}/{ApPaymentRoutes.OpenInvoices}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<OpenSupplierInvoiceDto>>(cancellationToken) ?? [];
    }

    /// <exception cref="ApiProblemException">422 MM-E-952~958, 964.</exception>
    public async Task<ApPaymentDto> CreateAsync(SaveApPaymentRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, ApPaymentRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 as for create, MM-E-966; 409 Common-E-004.</exception>
    public async Task<ApPaymentDto> UpdateAsync(long id, SaveApPaymentRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, PaymentUri(id)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">409 Common-E-004.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var uri = $"{PaymentUri(id)}?updatedAt={Uri.EscapeDataString(updatedAt.ToString("O", CultureInfo.InvariantCulture))}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Delete, uri), cancellationToken);
    }

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    private static string PaymentUri(long id) => $"{ApPaymentRoutes.Base}/{id.ToString(CultureInfo.InvariantCulture)}";

    private static async Task<ApPaymentDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<ApPaymentDto>(cancellationToken)
            ?? throw new InvalidOperationException("AP payment API returned an empty body.");
}
