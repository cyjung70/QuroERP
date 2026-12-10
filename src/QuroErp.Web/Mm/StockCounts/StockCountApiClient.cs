using System.Globalization;
using QuroErp.Contracts.Mm.StockCounts;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Mm.StockCounts;

/// <summary>Stock count API client (api/mm/stock-counts, MM-UC-006).</summary>
public sealed class StockCountApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Counts that match the conditions, newest first (at most <see cref="StockCountRoutes.MaxListSize"/>).</summary>
    public async Task<IReadOnlyList<StockCountSummaryDto>> SearchAsync(StockCountSearchQuery query, CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        Add(parameters, "ctNo", query.CtNo?.Trim());
        Add(parameters, "warehouseId", query.WarehouseId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "from", query.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "to", query.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var uri = parameters.Count == 0 ? StockCountRoutes.Base : $"{StockCountRoutes.Base}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<StockCountSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>The count with exactly this number, or null.</summary>
    public async Task<StockCountDto?> FindByNoAsync(string ctNo, CancellationToken cancellationToken)
    {
        var number = ctNo.Trim().ToUpperInvariant();
        var found = (await SearchAsync(new StockCountSearchQuery { CtNo = number }, cancellationToken)).FirstOrDefault(c => c.CtNo == number);
        return found is null ? null : await GetAsync(found.Id, cancellationToken);
    }

    /// <summary>
    /// The count list of the warehouse: one line per item, Location and Lot with its book qty and amount at the count date
    /// (MM-BR-301, MM-BR-302, MM-BR-703).
    /// </summary>
    /// <exception cref="ApiProblemException">422 for a warehouse that is not in use or is the consignment warehouse.</exception>
    public async Task<StockCountSheetDto> SheetAsync(StockCountSheetQuery query, CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        Add(parameters, "warehouseId", query.WarehouseId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "ctDt", query.CtDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "itemClass", query.ItemClass);
        Add(parameters, "itemId", query.ItemId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "validFlag", query.ValidFlag);
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, $"{StockCountRoutes.Sheet}?{string.Join('&', parameters)}"), cancellationToken);
        return await response.Content.ReadFromJsonAsync<StockCountSheetDto>(cancellationToken)
               ?? throw new InvalidOperationException("Stock count API returned an empty sheet.");
    }

    /// <exception cref="ApiProblemException">404 Common-E-006 when the count is gone.</exception>
    public async Task<StockCountDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, CountUri(id)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 MM-E-3nn, MM-E-0nn (negative stock), MM-E-355/356 (Lot).</exception>
    public async Task<StockCountDto> CreateAsync(SaveStockCountRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, StockCountRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Changes the remarks only (MM-BR-307).</summary>
    /// <exception cref="ApiProblemException">422 MM-E-307 for any other change, 409 Common-E-004.</exception>
    public async Task<StockCountDto> UpdateAsync(long id, SaveStockCountRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, CountUri(id)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Deletes the count and reverses its stock movements (MM-BR-307).</summary>
    /// <exception cref="ApiProblemException">422 (negative stock, closed month), 409 Common-E-004.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var uri = $"{CountUri(id)}?updatedAt={Uri.EscapeDataString(updatedAt.ToString("O", CultureInfo.InvariantCulture))}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Delete, uri), cancellationToken);
    }

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    private static string CountUri(long id) => $"{StockCountRoutes.Base}/{id.ToString(CultureInfo.InvariantCulture)}";

    private static async Task<StockCountDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<StockCountDto>(cancellationToken)
            ?? throw new InvalidOperationException("Stock count API returned an empty body.");
}
