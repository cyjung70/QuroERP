using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Customer center API client (api/sd/reports/customer-center, SD-UC-046).</summary>
public sealed class CustomerCenterApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The customers with their contacts and current AR balance, by customer name (SD-BR-812).</summary>
    public async Task<IReadOnlyList<CustomerCenterRowDto>> RowsAsync(CustomerCenterQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CustomerCenterRoutes.Base, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<CustomerCenterRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF or XLSX.</summary>
    public async Task<DownloadedFile> FileAsync(CustomerCenterQuery query, bool pdf, CancellationToken cancellationToken)
    {
        var suffix = pdf ? CustomerCenterRoutes.PdfSuffix : CustomerCenterRoutes.XlsxSuffix;
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CustomerCenterRoutes.Base + suffix, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "customer-center" + suffix : name);
    }

    private static string Uri(string route, CustomerCenterQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "customerName", query.CustomerName);
        Add(parameters, "phone", query.Phone);
        Add(parameters, "address", query.Address);
        Add(parameters, "validFlag", query.ValidFlag);
        Add(parameters, "rows", query.Rows?.ToString(CultureInfo.InvariantCulture));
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
