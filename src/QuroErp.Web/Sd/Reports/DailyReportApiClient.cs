using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Daily report API client (api/sd/reports/daily, SD-UC-042).</summary>
public sealed class DailyReportApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The day's invoices, Credit Memos, goods receipts, payments and receipts (SD-BR-810).</summary>
    public async Task<DailyReportDto> GetAsync(DailyReportQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(DailyReportRoutes.Report, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<DailyReportDto>(cancellationToken))!;
    }

    /// <summary>The day's sales per customer and receipts as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(DailyReportQuery query, CancellationToken cancellationToken)
    {
        var route = DailyReportRoutes.Report + DailyReportRoutes.PdfSuffix;
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "daily-report" + DailyReportRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, DailyReportQuery query) =>
        query.CurDt is { } day ? $"{route}?curDt={day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" : route;
}
