using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Sales analysis API client (api/sd/reports/sales-by-*, SD-UC-011 to SD-UC-018, SD-UC-022).</summary>
public sealed class SalesAnalysisApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The rows of one view (a <see cref="SalesAnalysisRoutes"/> route).</summary>
    public async Task<IReadOnlyList<T>> RowsAsync<T>(string route, SalesAnalysisQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<T>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF or XLSX (SD-BR-969).</summary>
    public async Task<DownloadedFile> FileAsync(string route, SalesAnalysisQuery query, bool pdf, CancellationToken cancellationToken)
    {
        var suffix = pdf ? SalesAnalysisRoutes.PdfSuffix : SalesAnalysisRoutes.XlsxSuffix;
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route + suffix, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? route[(route.LastIndexOf('/') + 1)..] + suffix : name);
    }

    /// <summary>The query string of the conditions, in a fixed order; empty conditions are left out.</summary>
    public static string Uri(string route, SalesAnalysisQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "year", query.Year?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "cName", query.CName);
        foreach (var id in query.CustomerIds ?? [])
        {
            Add(parameters, "customerIds", id.ToString(CultureInfo.InvariantCulture));
        }
        Add(parameters, "itemType", query.ItemType);
        Add(parameters, "itemClass", query.ItemClass);
        Add(parameters, "validFlag", query.ValidFlag);
        Add(parameters, "itemCd", query.ItemCd);
        Add(parameters, "itemId", query.ItemId?.ToString(CultureInfo.InvariantCulture));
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
