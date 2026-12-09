using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Period sales report API client (api/sd/reports/period-sales-by-*, SD-UC-019): one route per row basis.</summary>
public sealed class PeriodSalesApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The rows of the row basis for the query's year (SD-BR-965, SD-BR-966).</summary>
    public async Task<IReadOnlyList<PeriodSalesRowDto>> RowsAsync(PeriodSalesView view, PeriodSalesQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(PeriodSalesRoutes.Of(view), query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<PeriodSalesRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(PeriodSalesView view, PeriodSalesQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(PeriodSalesRoutes.Of(view) + PeriodSalesRoutes.PdfSuffix, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? PeriodSalesRoutes.FileNameOf(view) + PeriodSalesRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, PeriodSalesQuery query) =>
        query.Yyyy is { } yyyy ? $"{route}?yyyy={yyyy.ToString(CultureInfo.InvariantCulture)}" : route;
}
