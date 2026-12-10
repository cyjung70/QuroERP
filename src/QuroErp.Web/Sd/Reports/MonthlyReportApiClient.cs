using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Monthly report API client (api/sd/reports/monthly, SD-UC-043).</summary>
public sealed class MonthlyReportApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The items of the as-of date for this year, the month before last, last month and this month (SD-BR-811).</summary>
    public async Task<MonthlyReportDto> GetAsync(MonthlyReportQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(MonthlyReportRoutes.Report, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<MonthlyReportDto>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(MonthlyReportQuery query, CancellationToken cancellationToken)
    {
        var route = MonthlyReportRoutes.Report + MonthlyReportRoutes.PdfSuffix;
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "monthly-report" + MonthlyReportRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, MonthlyReportQuery query) =>
        query.CurDt is { } day ? $"{route}?curDt={day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" : route;
}
