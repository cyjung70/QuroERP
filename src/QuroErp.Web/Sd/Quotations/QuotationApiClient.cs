using System.Globalization;
using QuroErp.Contracts.Sd.Quotations;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Quotations;

/// <summary>Quotation API client (api/sd/quotations, SD-UC-053).</summary>
public sealed class QuotationApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Quotations that match the conditions, newest first (at most <see cref="QuotationRoutes.MaxListSize"/>).</summary>
    public async Task<IReadOnlyList<QuotationSummaryDto>> SearchAsync(QuotationSearchQuery query, CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        Add(parameters, "quotationNo", query.QuotationNo?.Trim());
        Add(parameters, "customerId", query.CustomerId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "status", query.Status);
        Add(parameters, "fromDt", Date(query.FromDt));
        Add(parameters, "toDt", Date(query.ToDt));
        var uri = parameters.Count == 0 ? QuotationRoutes.Base : $"{QuotationRoutes.Base}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<QuotationSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>The quotation with exactly this number, or null.</summary>
    public async Task<QuotationDto?> FindByNoAsync(string quotationNo, CancellationToken cancellationToken)
    {
        var number = quotationNo.Trim().ToUpperInvariant();
        var found = (await SearchAsync(new QuotationSearchQuery(number, null, null, null, null), cancellationToken))
            .FirstOrDefault(q => q.QuotationNo == number);
        return found is null ? null : await GetAsync(found.Id, cancellationToken);
    }

    /// <exception cref="ApiProblemException">404 Common-E-006 when the quotation is gone.</exception>
    public async Task<QuotationDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, QuotationUri(id)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 SD-E-653 or the sales order line errors (SD-BR-651).</exception>
    public async Task<QuotationDto> CreateAsync(SaveQuotationRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, QuotationRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 as for create and SD-E-656 (SD-BR-656); 409 Common-E-004.</exception>
    public async Task<QuotationDto> UpdateAsync(long id, SaveQuotationRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, QuotationUri(id)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 SD-E-656, 409 Common-E-004.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var uri = $"{QuotationUri(id)}?updatedAt={Uri.EscapeDataString(updatedAt.ToString("O", CultureInfo.InvariantCulture))}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Delete, uri), cancellationToken);
    }

    /// <summary>Marks the quotation lost with the reason (SD-BR-655).</summary>
    /// <exception cref="ApiProblemException">422 SD-E-655, Common-E-005 without a reason; 409 Common-E-004.</exception>
    public Task<QuotationDto> MarkLostAsync(long id, MarkQuotationLostRequest request, CancellationToken cancellationToken) =>
        PostAsync($"{QuotationUri(id)}/{QuotationRoutes.Lost}", request, cancellationToken);

    /// <summary>Takes a lost quotation back to OP (SD-BR-655).</summary>
    /// <exception cref="ApiProblemException">422 SD-E-655; 409 Common-E-004.</exception>
    public Task<QuotationDto> ReopenAsync(long id, ReopenQuotationRequest request, CancellationToken cancellationToken) =>
        PostAsync($"{QuotationUri(id)}/{QuotationRoutes.Reopen}", request, cancellationToken);

    /// <summary>The quotation form as PDF in the user's language (SD-BR-659).</summary>
    public async Task<DownloadedFile> PdfAsync(long id, string quotationNo, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, $"{QuotationUri(id)}/{QuotationRoutes.Print}"), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? quotationNo + ".pdf" : name);
    }

    private async Task<QuotationDto> PostAsync<T>(string uri, T body, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(body) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    private static string? Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    private static string QuotationUri(long id) => $"{QuotationRoutes.Base}/{id.ToString(CultureInfo.InvariantCulture)}";

    private static async Task<QuotationDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<QuotationDto>(cancellationToken)
            ?? throw new InvalidOperationException("Quotation API returned an empty body.");
}
