using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Customer statement report API client (api/sd/reports/customer-statement and -detail, SD-UC-038, SD-UC-039).</summary>
public sealed class CustomerStatementApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The customers per currency with a balance on the period end, and the totals (SD-BR-807, SD-BR-821).</summary>
    public async Task<CustomerStatementReportDto> SummaryAsync(CustomerStatementQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CustomerStatementRoutes.Summary, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<CustomerStatementReportDto>(cancellationToken))!;
    }

    /// <summary>The statements of the query's customers for the period (SD-BR-807).</summary>
    public async Task<CustomerStatementDetailDto> DetailAsync(CustomerStatementQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CustomerStatementRoutes.Detail, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<CustomerStatementDetailDto>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF; the statements one customer and currency per page.</summary>
    public async Task<DownloadedFile> PdfAsync(CustomerStatementQuery query, bool detail, CancellationToken cancellationToken)
    {
        var route = (detail ? CustomerStatementRoutes.Detail : CustomerStatementRoutes.Summary) + CustomerStatementRoutes.PdfSuffix;
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name)
                ? (detail ? "customer-statement-detail" : "customer-statement") + CustomerStatementRoutes.PdfSuffix
                : name);
    }

    private static string Uri(string route, CustomerStatementQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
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
