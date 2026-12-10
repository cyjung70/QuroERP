using System.Globalization;
using QuroErp.Contracts.Bc.Tax;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>US Sales Tax report API client (api/sd/reports/sales-tax, SD-UC-049) and the tax areas its condition picks from.</summary>
public sealed class SalesTaxApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The rows of the conditions (SD-BR-982).</summary>
    public async Task<SalesTaxReportDto> GetAsync(SalesTaxQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(SalesTaxRoutes.Base, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<SalesTaxReportDto>(cancellationToken))!;
    }

    /// <summary>The report as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(SalesTaxQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(SalesTaxRoutes.Pdf, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "sales-tax.pdf" : name);
    }

    /// <summary>The tax areas whose code or name has the keyword, in code order (api/bc/tax-areas, any signed-in user reads).</summary>
    public async Task<IReadOnlyList<TaxAreaSummaryDto>> TaxAreasAsync(string? keyword, CancellationToken cancellationToken)
    {
        var route = string.IsNullOrWhiteSpace(keyword)
            ? TaxAreaRoutes.Base
            : $"{TaxAreaRoutes.Base}?keyword={System.Uri.EscapeDataString(keyword.Trim())}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, route), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<TaxAreaSummaryDto>>(cancellationToken) ?? [];
    }

    private static string Uri(string route, SalesTaxQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "stateCode", query.StateCode);
        Add(parameters, "taxAreaId", query.TaxAreaId?.ToString(CultureInfo.InvariantCulture));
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
