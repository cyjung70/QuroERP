using System.Globalization;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.Reports;

/// <summary>Item transaction report API client (api/mm/reports/item-transactions, MM-UC-025).</summary>
public sealed class ItemTransactionApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The item's rows in the period, newest first.</summary>
    /// <exception cref="ApiProblemException">400 Common-E-005 without an item, Common-E-002 when from is after to.</exception>
    public async Task<IReadOnlyList<ItemTransactionRowDto>> RowsAsync(ItemTransactionQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ItemTransactionRoutes.Base, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<ItemTransactionRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF.</summary>
    public async Task<DownloadedFile> PdfAsync(ItemTransactionQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(ItemTransactionRoutes.Base + ItemTransactionRoutes.PdfSuffix, query)),
            cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "item-transactions.pdf" : name);
    }

    private static string Uri(string route, ItemTransactionQuery query)
    {
        var parameters = new List<string>();
        if (query.ItemId is { } itemId)
        {
            parameters.Add("itemId=" + itemId.ToString(CultureInfo.InvariantCulture));
        }
        if (query.From is { } from)
        {
            parameters.Add("from=" + from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        if (query.To is { } to)
        {
            parameters.Add("to=" + to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        return parameters.Count == 0 ? route : $"{route}?{string.Join('&', parameters)}";
    }
}
