using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Monthly average sales API client (api/sd/reports/monthly-average-sales and -detail, SD-UC-023, SD-UC-024).</summary>
public sealed class MonthlyAverageSalesApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The rows by item class, or with <paramref name="detail"/> by item of one item class.</summary>
    /// <exception cref="ApiProblemException">400 Common-E-005 for the detail without an item class.</exception>
    public async Task<IReadOnlyList<MonthlyAverageSalesRowDto>> RowsAsync(
        MonthlyAverageSalesQuery query, bool detail, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(RouteOf(detail), query, detail)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<MonthlyAverageSalesRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF or XLSX.</summary>
    public async Task<DownloadedFile> FileAsync(MonthlyAverageSalesQuery query, bool detail, bool pdf, CancellationToken cancellationToken)
    {
        var suffix = pdf ? MonthlyAverageSalesRoutes.PdfSuffix : MonthlyAverageSalesRoutes.XlsxSuffix;
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(RouteOf(detail) + suffix, query, detail)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? (detail ? "monthly-average-sales-detail" : "monthly-average-sales") + suffix : name);
    }

    private static string RouteOf(bool detail) => detail ? MonthlyAverageSalesRoutes.Detail : MonthlyAverageSalesRoutes.Summary;

    // The summary has no item class condition (SD-BR-967)
    private static string Uri(string route, MonthlyAverageSalesQuery query, bool detail)
    {
        var parameters = new List<string>();
        Add(parameters, "curDt", query.CurDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (detail)
        {
            Add(parameters, "itemClass", query.ItemClass);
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
