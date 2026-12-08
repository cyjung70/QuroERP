using System.Globalization;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.Reports;

/// <summary>AP status report API client (api/mm/reports/ap-status, MM-UC-022).</summary>
public sealed class ApStatusApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The open supplier invoices with the totals (MM-BR-974, MM-BR-981).</summary>
    /// <exception cref="ApiProblemException">400 SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<ApStatusReportDto> LinesAsync(ApStatusQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ApStatusRoutes.Lines, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<ApStatusReportDto>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(ApStatusQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ApStatusRoutes.Lines + ApStatusRoutes.PdfSuffix, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "ap-status" + ApStatusRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, ApStatusQuery query)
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
