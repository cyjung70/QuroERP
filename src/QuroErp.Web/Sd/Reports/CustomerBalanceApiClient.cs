using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Customer balance report API client (api/sd/reports/customer-balance and -detail, SD-UC-035, SD-UC-036).</summary>
public sealed class CustomerBalanceApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The customers per currency with an as-of balance, and the totals (SD-BR-805, SD-BR-821).</summary>
    public async Task<CustomerBalanceReportDto<CustomerBalanceRowDto>> SummaryAsync(CustomerBalanceQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CustomerBalanceRoutes.Summary, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<CustomerBalanceReportDto<CustomerBalanceRowDto>>(cancellationToken))!;
    }

    /// <summary>The documents with a balance of the query's customers, with each customer's running balance (SD-BR-805).</summary>
    public async Task<CustomerBalanceReportDto<CustomerBalanceDetailRowDto>> DetailAsync(
        CustomerBalanceQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CustomerBalanceRoutes.Detail, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<CustomerBalanceReportDto<CustomerBalanceDetailRowDto>>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(CustomerBalanceQuery query, bool detail, CancellationToken cancellationToken)
    {
        var route = (detail ? CustomerBalanceRoutes.Detail : CustomerBalanceRoutes.Summary) + CustomerBalanceRoutes.PdfSuffix;
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? (detail ? "customer-balance-detail" : "customer-balance") + CustomerBalanceRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, CustomerBalanceQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "cName", query.CName);
        Add(parameters, "rows", query.Rows?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "currencyCode", query.CurrencyCode);
        foreach (var id in query.CustomerIds ?? [])
        {
            Add(parameters, "customerIds", id.ToString(CultureInfo.InvariantCulture));
        }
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
