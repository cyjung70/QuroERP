using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>AR status report API client (api/sd/reports/ar-status, SD-UC-034).</summary>
public sealed class ArStatusApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The open invoices and Credit Memos with the totals (SD-BR-804, SD-BR-821).</summary>
    /// <exception cref="ApiProblemException">400 SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<ArStatusReportDto> LinesAsync(ArStatusQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ArStatusRoutes.Lines, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<ArStatusReportDto>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(ArStatusQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ArStatusRoutes.Lines + ArStatusRoutes.PdfSuffix, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "ar-status" + ArStatusRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, ArStatusQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "curDt", query.CurDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "days", query.Days?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "currencyCode", query.CurrencyCode);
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
