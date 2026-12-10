using System.Globalization;
using QuroErp.Contracts.Sd.CreditMemos;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.CreditMemos;

/// <summary>Credit Memo (price adjustment) API client (api/sd/credit-memos, SD-UC-004).</summary>
public sealed class CreditMemoApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Credit Memos that match the conditions, newest first (at most <see cref="CreditMemoRoutes.MaxListSize"/>).</summary>
    public async Task<IReadOnlyList<CreditMemoSummaryDto>> SearchAsync(CreditMemoSearchQuery query, CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        Add(parameters, "dnNo", query.DnNo?.Trim());
        Add(parameters, "customerId", query.CustomerId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "customerName", query.CustomerName?.Trim());
        Add(parameters, "fromDt", Date(query.FromDt));
        Add(parameters, "toDt", Date(query.ToDt));
        var uri = parameters.Count == 0 ? CreditMemoRoutes.Base : $"{CreditMemoRoutes.Base}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<CreditMemoSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>The Credit Memo with exactly this number, or null.</summary>
    public async Task<CreditMemoDto?> FindByNoAsync(string dnNo, CancellationToken cancellationToken)
    {
        var number = dnNo.Trim().ToUpperInvariant();
        var found = (await SearchAsync(new CreditMemoSearchQuery(number, null, null, null), cancellationToken)).FirstOrDefault(s => s.DnNo == number);
        return found is null ? null : await GetAsync(found.Id, cancellationToken);
    }

    /// <exception cref="ApiProblemException">404 Common-E-006 when the Credit Memo is gone or an invoice (SD-BR-120).</exception>
    public async Task<CreditMemoDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, MemoUri(id)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 SD-E-201, 202, 207, 215, 231, Common-E-005.</exception>
    public async Task<CreditMemoDto> CreateAsync(SaveCreditMemoRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, CreditMemoRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 as for create, SD-E-203, 212, 213, 214; 409 Common-E-004.</exception>
    public async Task<CreditMemoDto> UpdateAsync(long id, SaveCreditMemoRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, MemoUri(id)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 SD-E-203, 214; 409 Common-E-004.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var uri = $"{MemoUri(id)}?updatedAt={Uri.EscapeDataString(updatedAt.ToString("O", CultureInfo.InvariantCulture))}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Delete, uri), cancellationToken);
    }

    /// <summary>The Credit Memo as PDF in the user's language.</summary>
    public Task<DownloadedFile> CreditMemoPdfAsync(long id, string dnNo, CancellationToken cancellationToken) =>
        DownloadAsync($"{MemoUri(id)}/{CreditMemoRoutes.PrintCreditMemo}", dnNo, cancellationToken);

    /// <summary>The KR amended tax invoice as PDF (SD-BR-232).</summary>
    /// <exception cref="ApiProblemException">422 SD-E-134.</exception>
    public Task<DownloadedFile> TaxInvoicePdfAsync(long id, string dnNo, CancellationToken cancellationToken) =>
        DownloadAsync($"{MemoUri(id)}/{CreditMemoRoutes.PrintTaxInvoice}", dnNo + "-tax", cancellationToken);

    private async Task<DownloadedFile> DownloadAsync(string uri, string name, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        var file = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(file) ? name + ".pdf" : file);
    }

    private static string? Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    private static string MemoUri(long id) => $"{CreditMemoRoutes.Base}/{id.ToString(CultureInfo.InvariantCulture)}";

    private static async Task<CreditMemoDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<CreditMemoDto>(cancellationToken)
            ?? throw new InvalidOperationException("Credit Memo API returned an empty body.");
}
