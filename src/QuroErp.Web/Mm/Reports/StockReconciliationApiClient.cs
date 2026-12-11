using System.Globalization;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.Reports;

/// <summary>Stock reconciliation API client (api/mm/reports/stock-reconciliations, MM-UC-019).</summary>
public sealed class StockReconciliationApiClient(HttpClient http, AccessTokenProvider tokens)
{
    public async Task<IReadOnlyList<StockReconciliationRowDto>> RowsAsync(StockReconciliationQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(StockReconciliationRoutes.Base, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<StockReconciliationRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(StockReconciliationQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens,
            new HttpRequestMessage(HttpMethod.Get, Uri(StockReconciliationRoutes.Base + StockReconciliationRoutes.PdfSuffix, query)),
            cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            string.IsNullOrEmpty(name) ? "stock-reconciliation" + StockReconciliationRoutes.PdfSuffix : name);
    }

    private static string Uri(string route, StockReconciliationQuery query)
    {
        var parameters = new List<string>();
        if (query.WarehouseId is { } warehouseId)
        {
            parameters.Add("warehouseId=" + warehouseId.ToString(CultureInfo.InvariantCulture));
        }
        if (query.ItemId is { } itemId)
        {
            parameters.Add("itemId=" + itemId.ToString(CultureInfo.InvariantCulture));
        }
        parameters.Add("onlyDifferences=" + (query.OnlyDifferences ? "true" : "false"));
        return $"{route}?{string.Join('&', parameters)}";
    }
}
