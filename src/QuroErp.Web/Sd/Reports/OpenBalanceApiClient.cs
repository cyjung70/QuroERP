using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Open balance report API client (api/sd/reports/open-balance, SD-UC-041).</summary>
public sealed class OpenBalanceApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The customer's documents with a current balance and the totals (SD-BR-809, SD-BR-821).</summary>
    /// <exception cref="ApiProblemException">400 Common-E-005 without a customer, 404 Common-E-006 for an unknown customer.</exception>
    public async Task<OpenBalanceReportDto> GetAsync(OpenBalanceQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(OpenBalanceRoutes.Report, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<OpenBalanceReportDto>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(OpenBalanceQuery query, CancellationToken cancellationToken)
    {
        var route = OpenBalanceRoutes.Report + OpenBalanceRoutes.PdfSuffix;
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "open-balance" + OpenBalanceRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, OpenBalanceQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "customerId", query.CustomerId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "currencyCode", query.CurrencyCode);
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
