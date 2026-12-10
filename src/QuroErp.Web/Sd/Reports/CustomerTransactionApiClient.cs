using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Customer transaction report API client (api/sd/reports/customer-transactions, SD-UC-040).</summary>
public sealed class CustomerTransactionApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The customer's documents of the period, oldest first (SD-BR-808).</summary>
    /// <exception cref="ApiProblemException">400 Common-E-005 without a customer, 404 Common-E-006 for an unknown customer.</exception>
    public async Task<CustomerTransactionReportDto> ReportAsync(CustomerTransactionQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CustomerTransactionRoutes.Base, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<CustomerTransactionReportDto>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(CustomerTransactionQuery query, CancellationToken cancellationToken)
    {
        var route = CustomerTransactionRoutes.Base + CustomerTransactionRoutes.PdfSuffix;
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? "customer-transactions" + CustomerTransactionRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, CustomerTransactionQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "customerId", query.CustomerId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "from", query.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "to", query.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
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
