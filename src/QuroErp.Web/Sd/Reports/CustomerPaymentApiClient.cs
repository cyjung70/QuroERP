using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Customer payment list API client (api/sd/reports/customer-payment, SD-UC-037).</summary>
public sealed class CustomerPaymentApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The receipts of the period by customer and receipt number, with a total per currency (SD-BR-806).</summary>
    public async Task<CustomerPaymentReportDto> LinesAsync(CustomerPaymentQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CustomerPaymentRoutes.Lines, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<CustomerPaymentReportDto>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(CustomerPaymentQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CustomerPaymentRoutes.Lines + CustomerPaymentRoutes.PdfSuffix, query)),
            cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? "customer-payment" + CustomerPaymentRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, CustomerPaymentQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "cName", query.CName);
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
