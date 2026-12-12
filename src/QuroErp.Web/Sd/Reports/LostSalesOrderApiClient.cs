using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Lost sales order report API client (api/sd/reports/lost-sales-order and -detail, SD-UC-008, SD-UC-009).</summary>
public sealed class LostSalesOrderApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The item classes of the conditions (SD-BR-962).</summary>
    public async Task<IReadOnlyList<LostSalesOrderRowDto>> SummaryAsync(LostSalesOrderQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(LostSalesOrderRoutes.Summary, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<LostSalesOrderRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The lost order lines of the conditions (SD-BR-963).</summary>
    public async Task<IReadOnlyList<LostSalesOrderDetailRowDto>> DetailAsync(LostSalesOrderQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(LostSalesOrderRoutes.Detail, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<LostSalesOrderDetailRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF or XLSX (SD-BR-969).</summary>
    public async Task<DownloadedFile> FileAsync(LostSalesOrderQuery query, bool detail, bool pdf, CancellationToken cancellationToken)
    {
        var suffix = pdf ? LostSalesOrderRoutes.PdfSuffix : LostSalesOrderRoutes.XlsxSuffix;
        var route = detail ? LostSalesOrderRoutes.Detail : LostSalesOrderRoutes.Summary;
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route + suffix, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? (detail ? "lost-sales-order-detail" : "lost-sales-order") + suffix : name);
    }

    private static string Uri(string route, LostSalesOrderQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "itemType", query.ItemType);
        Add(parameters, "itemClass", query.ItemClass);
        Add(parameters, "validFlag", query.ValidFlag);
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "itemCd", query.ItemCd);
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
