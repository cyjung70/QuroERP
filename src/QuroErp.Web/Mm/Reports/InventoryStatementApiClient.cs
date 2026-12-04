using System.Globalization;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.Reports;

/// <summary>Inventory statement API client (api/mm/reports/inventory-statement and -detail, MM-UC-014, MM-UC-015).</summary>
public sealed class InventoryStatementApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The rows by item class, or with <paramref name="detail"/> by item of one item class.</summary>
    /// <exception cref="ApiProblemException">400 Common-E-005 for the detail without an item class.</exception>
    public async Task<IReadOnlyList<InventoryStatementRowDto>> RowsAsync(
        InventoryStatementQuery query, bool detail, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(RouteOf(detail), query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<InventoryStatementRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF or XLSX.</summary>
    public async Task<DownloadedFile> FileAsync(InventoryStatementQuery query, bool detail, bool pdf, CancellationToken cancellationToken)
    {
        var suffix = pdf ? InventoryStatementRoutes.PdfSuffix : InventoryStatementRoutes.XlsxSuffix;
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(RouteOf(detail) + suffix, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? (detail ? "inventory-statement-detail" : "inventory-statement") + suffix : name);
    }

    private static string RouteOf(bool detail) => detail ? InventoryStatementRoutes.Detail : InventoryStatementRoutes.Summary;

    private static string Uri(string route, InventoryStatementQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "curDt", query.CurDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "itemType", query.ItemType);
        Add(parameters, "itemClass", query.ItemClass);
        Add(parameters, "validFlag", query.ValidFlag);
        Add(parameters, "warehouseId", query.WarehouseId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "itemCd", query.ItemCd);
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
