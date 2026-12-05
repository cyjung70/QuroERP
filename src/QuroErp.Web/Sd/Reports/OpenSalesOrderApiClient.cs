using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Open sales order report API client (api/sd/reports/open-sales-order and -detail, SD-UC-006, SD-UC-007).</summary>
public sealed class OpenSalesOrderApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The customers of the conditions (SD-BR-960).</summary>
    public async Task<IReadOnlyList<OpenSalesOrderRowDto>> SummaryAsync(OpenSalesOrderQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(OpenSalesOrderRoutes.Summary, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<OpenSalesOrderRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The order lines still to ship, of the query's customer or every customer of the conditions (SD-BR-961).</summary>
    public async Task<IReadOnlyList<OpenSalesOrderDetailRowDto>> DetailAsync(OpenSalesOrderQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(OpenSalesOrderRoutes.Detail, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<OpenSalesOrderDetailRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF or XLSX (SD-BR-969).</summary>
    public async Task<DownloadedFile> FileAsync(OpenSalesOrderQuery query, bool detail, bool pdf, CancellationToken cancellationToken)
    {
        var suffix = pdf ? OpenSalesOrderRoutes.PdfSuffix : OpenSalesOrderRoutes.XlsxSuffix;
        var route = detail ? OpenSalesOrderRoutes.Detail : OpenSalesOrderRoutes.Summary;
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route + suffix, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? (detail ? "open-sales-order-detail" : "open-sales-order") + suffix : name);
    }

    private static string Uri(string route, OpenSalesOrderQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "cName", query.CName);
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
