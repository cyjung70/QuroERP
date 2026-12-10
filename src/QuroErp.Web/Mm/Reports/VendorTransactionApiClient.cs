using System.Globalization;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.Reports;

/// <summary>Vendor transaction report API client (api/mm/reports/vendor-transactions, MM-UC-027).</summary>
public sealed class VendorTransactionApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The vendor's documents of the period, latest first (MM-BR-976).</summary>
    /// <exception cref="ApiProblemException">400 Common-E-005 without a vendor, 404 Common-E-006 for an unknown vendor.</exception>
    public async Task<VendorTransactionReportDto> ReportAsync(VendorTransactionQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(VendorTransactionRoutes.Base, query)), cancellationToken);
        return (await response.Content.ReadFromJsonAsync<VendorTransactionReportDto>(cancellationToken))!;
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(VendorTransactionQuery query, CancellationToken cancellationToken)
    {
        var route = VendorTransactionRoutes.Base + VendorTransactionRoutes.PdfSuffix;
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? "vendor-transactions" + VendorTransactionRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, VendorTransactionQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "vendorId", query.VendorId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "from", query.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "to", query.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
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
