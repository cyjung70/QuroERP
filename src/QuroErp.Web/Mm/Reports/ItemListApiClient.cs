using System.Globalization;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.Reports;

/// <summary>Item stock list API client (api/mm/reports/item-list, MM-UC-009).</summary>
public sealed class ItemListApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>MM-BR-654: one page of 100 rows of the conditions (query.Page, default 1) and their row count.</summary>
    public async Task<ItemListPageDto> PageAsync(ItemListQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ItemListRoutes.Base, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<ItemListPageDto>(cancellationToken) ?? new ItemListPageDto([], 0);
    }

    /// <summary>Every row of the conditions as PDF or XLSX (MM-BR-653, MM-BR-654); the page is not sent.</summary>
    public async Task<DownloadedFile> FileAsync(ItemListQuery query, bool pdf, CancellationToken cancellationToken)
    {
        var suffix = pdf ? ItemListRoutes.PdfSuffix : ItemListRoutes.XlsxSuffix;
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ItemListRoutes.Base + suffix, query, withPage: false)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "item-list" + suffix : name);
    }

    private static string Uri(string route, ItemListQuery query, bool withPage = true)
    {
        var parameters = new List<string>();
        Add(parameters, "itemType", query.ItemType);
        Add(parameters, "itemClass", query.ItemClass);
        Add(parameters, "itemCd", query.ItemCd);
        Add(parameters, "validFlag", query.ValidFlag);
        Add(parameters, "stockOption", query.StockOption?.ToString());
        Add(parameters, "warehouseId", query.WarehouseId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "rows", query.Rows?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "page", withPage ? query.Page?.ToString(CultureInfo.InvariantCulture) : null);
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
