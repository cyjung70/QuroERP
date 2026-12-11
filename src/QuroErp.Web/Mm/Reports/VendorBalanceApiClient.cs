using System.Globalization;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.Reports;

/// <summary>Vendor balance report API client (api/mm/reports/vendor-balance and -detail, MM-UC-016, MM-UC-023).</summary>
public sealed class VendorBalanceApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The vendors per currency with the totals (MM-BR-978, MM-BR-981).</summary>
    public async Task<VendorBalanceReportDto<VendorBalanceRowDto>> SummaryAsync(VendorBalanceQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(VendorBalanceRoutes.Summary, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<VendorBalanceReportDto<VendorBalanceRowDto>>(cancellationToken))!;
    }

    /// <summary>The supplier invoices with a balance, of the query's vendors or every vendor of the conditions (MM-BR-975).</summary>
    public async Task<VendorBalanceReportDto<VendorBalanceDetailRowDto>> DetailAsync(VendorBalanceQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(VendorBalanceRoutes.Detail, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<VendorBalanceReportDto<VendorBalanceDetailRowDto>>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(VendorBalanceQuery query, bool detail, CancellationToken cancellationToken)
    {
        var route = (detail ? VendorBalanceRoutes.Detail : VendorBalanceRoutes.Summary) + VendorBalanceRoutes.PdfSuffix;
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? (detail ? "vendor-balance-detail" : "vendor-balance") + VendorBalanceRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, VendorBalanceQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "vName", query.VName);
        Add(parameters, "currencyCode", query.CurrencyCode);
        foreach (var id in query.VendorIds ?? [])
        {
            Add(parameters, "vendorIds", id.ToString(CultureInfo.InvariantCulture));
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
