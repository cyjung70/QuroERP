using System.Globalization;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.Reports;

/// <summary>KR purchase VAT report API client (api/mm/reports/vat-purchase, MM-UC-029).</summary>
public sealed class VatPurchaseApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The tax kind rows and the vendor rows of the period (MM-BR-982).</summary>
    public async Task<VatPurchaseReportDto> GetAsync(VatPurchaseQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(VatPurchaseRoutes.Base, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<VatPurchaseReportDto>(cancellationToken))!;
    }

    /// <summary>The report as PDF.</summary>
    public Task<DownloadedFile> PdfAsync(VatPurchaseQuery query, CancellationToken cancellationToken) =>
        DownloadAsync(VatPurchaseRoutes.Pdf, query, "vat-purchase.pdf", cancellationToken);

    /// <summary>The vendor rows as CSV.</summary>
    public Task<DownloadedFile> CsvAsync(VatPurchaseQuery query, CancellationToken cancellationToken) =>
        DownloadAsync(VatPurchaseRoutes.Csv, query, "vat-purchase.csv", cancellationToken);

    private async Task<DownloadedFile> DownloadAsync(string route, VatPurchaseQuery query, string fallbackName, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? fallbackName : name);
    }

    private static string Uri(string route, VatPurchaseQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "vendorId", query.VendorId?.ToString(CultureInfo.InvariantCulture));
        return parameters.Count == 0 ? route : $"{route}?{string.Join('&', parameters)}";
    }

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={System.Uri.EscapeDataString(value.Trim())}");
        }
    }
}
