using System.Globalization;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.Reports;

/// <summary>AP aging report API client (api/mm/reports/ap-aging, MM-UC-021).</summary>
public sealed class ApAgingApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The vendors per currency with the totals (MM-BR-973, MM-BR-981).</summary>
    /// <exception cref="ApiProblemException">400 SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<ApAgingReportDto> SummaryAsync(ApAgingQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ApAgingRoutes.Summary, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<ApAgingReportDto>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(ApAgingQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ApAgingRoutes.Summary + ApAgingRoutes.PdfSuffix, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "ap-aging" + ApAgingRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, ApAgingQuery query)
    {
        var parameters = new List<string>();
        if (query.CurDt is { } curDt)
        {
            parameters.Add("curDt=" + curDt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        if (query.Days is { } days)
        {
            parameters.Add("days=" + days.ToString(CultureInfo.InvariantCulture));
        }
        return parameters.Count == 0 ? route : $"{route}?{string.Join('&', parameters)}";
    }
}
