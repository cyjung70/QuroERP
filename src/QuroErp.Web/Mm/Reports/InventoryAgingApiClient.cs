using System.Globalization;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.Reports;

/// <summary>Inventory aging API client (api/mm/reports/inventory-aging and -detail, MM-UC-012, MM-UC-013).</summary>
public sealed class InventoryAgingApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The rows by item class, or with <paramref name="detail"/> by item of one item class.</summary>
    /// <exception cref="ApiProblemException">
    /// 400 Common-E-005 for the detail without an item class; 400 MM-E-655 when the term days are less than 1.
    /// </exception>
    public async Task<IReadOnlyList<InventoryAgingRowDto>> RowsAsync(InventoryAgingQuery query, bool detail, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(RouteOf(detail), query, detail)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<InventoryAgingRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(InventoryAgingQuery query, bool detail, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(RouteOf(detail) + InventoryAgingRoutes.PdfSuffix, query, detail)),
            cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? (detail ? "inventory-aging-detail" : "inventory-aging") + InventoryAgingRoutes.PdfSuffix : name);
    }

    private static string RouteOf(bool detail) => detail ? InventoryAgingRoutes.Detail : InventoryAgingRoutes.Summary;

    // The summary does not read the item class, so it is sent only for the detail
    private static string Uri(string route, InventoryAgingQuery query, bool detail)
    {
        var parameters = new List<string>();
        Add(parameters, "curDt", query.CurDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "terms", query.Terms?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "warehouseId", query.WarehouseId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "itemClass", detail ? query.ItemClass : null);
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
