using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.Reports;

/// <summary>Vendor center API client (api/mm/reports/vendor-center, MM-UC-026).</summary>
public sealed class VendorCenterApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The vendors with their current amount due per currency, by vendor name (MM-BR-977).</summary>
    public async Task<IReadOnlyList<VendorCenterRowDto>> RowsAsync(VendorCenterQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(VendorCenterRoutes.Base, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<VendorCenterRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(VendorCenterQuery query, CancellationToken cancellationToken)
    {
        const string route = VendorCenterRoutes.Base + VendorCenterRoutes.PdfSuffix;
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(route, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? "vendor-center" + VendorCenterRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, VendorCenterQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "vendorName", query.VendorName);
        Add(parameters, "validFlag", query.ValidFlag);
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
