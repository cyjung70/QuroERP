using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>KR sales VAT report API client (api/sd/reports/vat-sales, SD-UC-050).</summary>
public sealed class VatSalesApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The tax kind rows and the customer rows of the period (SD-BR-983).</summary>
    public async Task<VatSalesReportDto> GetAsync(VatSalesQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(VatSalesRoutes.Base, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<VatSalesReportDto>(cancellationToken))!;
    }

    /// <summary>The report as PDF.</summary>
    public Task<DownloadedFile> PdfAsync(VatSalesQuery query, CancellationToken cancellationToken) =>
        DownloadAsync(VatSalesRoutes.Pdf, query, "vat-sales.pdf", cancellationToken);

    /// <summary>The tax invoices as CSV (SD-BR-984).</summary>
    public Task<DownloadedFile> CsvAsync(VatSalesQuery query, CancellationToken cancellationToken) =>
        DownloadAsync(VatSalesRoutes.Csv, query, "vat-sales-tax-invoices.csv", cancellationToken);

    private async Task<DownloadedFile> DownloadAsync(string route, VatSalesQuery query, string fallbackName, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? fallbackName : name);
    }

    private static string Uri(string route, VatSalesQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "customerId", query.CustomerId?.ToString(CultureInfo.InvariantCulture));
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
