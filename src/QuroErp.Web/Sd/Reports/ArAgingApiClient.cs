using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>AR aging report API client (api/sd/reports/ar-aging and -detail, SD-UC-032, SD-UC-033).</summary>
public sealed class ArAgingApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The customers per currency with the totals (SD-BR-803, SD-BR-821).</summary>
    /// <exception cref="ApiProblemException">400 SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<ArAgingReportDto<ArAgingRowDto>> SummaryAsync(ArAgingQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ArAgingRoutes.Summary, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<ArAgingReportDto<ArAgingRowDto>>(cancellationToken))!;
    }

    /// <summary>The documents with a balance, of the query's customer or every customer (SD-BR-803).</summary>
    /// <exception cref="ApiProblemException">400 SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<ArAgingReportDto<ArAgingDetailRowDto>> DetailAsync(ArAgingQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ArAgingRoutes.Detail, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<ArAgingReportDto<ArAgingDetailRowDto>>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(ArAgingQuery query, bool detail, CancellationToken cancellationToken)
    {
        var route = (detail ? ArAgingRoutes.Detail : ArAgingRoutes.Summary) + ArAgingRoutes.PdfSuffix;
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? (detail ? "ar-aging-detail" : "ar-aging") + ArAgingRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, ArAgingQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "curDt", query.CurDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "days", query.Days?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "currencyCode", query.CurrencyCode);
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
