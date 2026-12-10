using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Customer list API client (api/sd/reports/customer-list, SD-UC-047).</summary>
public sealed class CustomerListApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The customers with their contacts, address and current AR balance, by customer name (SD-BR-813).</summary>
    public async Task<IReadOnlyList<CustomerListRowDto>> RowsAsync(CustomerListQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CustomerListRoutes.Base, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<CustomerListRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF or XLSX.</summary>
    public async Task<DownloadedFile> FileAsync(CustomerListQuery query, bool pdf, CancellationToken cancellationToken)
    {
        var suffix = pdf ? CustomerListRoutes.PdfSuffix : CustomerListRoutes.XlsxSuffix;
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CustomerListRoutes.Base + suffix, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "customer-list" + suffix : name);
    }

    private static string Uri(string route, CustomerListQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "customerName", query.CustomerName);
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
