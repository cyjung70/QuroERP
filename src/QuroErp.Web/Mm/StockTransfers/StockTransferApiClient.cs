using System.Globalization;
using QuroErp.Contracts.Mm.StockTransfers;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Mm.StockTransfers;

/// <summary>Stock transfer API client (api/mm/stock-transfers) for the stock transfer screen (MM-UC-018) and the PDA move (MM-UC-039).</summary>
public sealed class StockTransferApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Transfers, newest first (at most 1000). Every condition is optional; WarehouseId matches either side.</summary>
    public async Task<IReadOnlyList<StockTransferSummaryDto>> SearchAsync(StockTransferSearchQuery query, CancellationToken cancellationToken)
    {
        var parts = new List<string>();
        if (query.From is { } from)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"from={from:yyyy-MM-dd}"));
        }
        if (query.To is { } to)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"to={to:yyyy-MM-dd}"));
        }
        if (!string.IsNullOrWhiteSpace(query.TransferNo))
        {
            parts.Add("transferNo=" + Uri.EscapeDataString(query.TransferNo.Trim()));
        }
        if (query.WarehouseId is { } warehouseId)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"warehouseId={warehouseId}"));
        }
        if (!string.IsNullOrWhiteSpace(query.MovType))
        {
            parts.Add("movType=" + Uri.EscapeDataString(query.MovType.Trim()));
        }
        var uri = parts.Count == 0 ? StockTransferRoutes.Base : StockTransferRoutes.Base + "?" + string.Join('&', parts);
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<StockTransferSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>The transfer with this exact number, or null.</summary>
    public async Task<StockTransferDto?> FindByNoAsync(string transferNo, CancellationToken cancellationToken)
    {
        var rows = await SearchAsync(new StockTransferSearchQuery { TransferNo = transferNo }, cancellationToken);
        var row = rows.FirstOrDefault(r => string.Equals(r.TransferNo, transferNo.Trim(), StringComparison.OrdinalIgnoreCase));
        return row is null ? null : await GetAsync(row.Id, cancellationToken);
    }

    /// <summary>One transfer with its lines.</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006.</exception>
    public async Task<StockTransferDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        var uri = string.Create(CultureInfo.InvariantCulture, $"{StockTransferRoutes.Base}/{id}");
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<StockTransferDto>(cancellationToken)
            ?? throw new InvalidOperationException("The stock transfer API returned no transfer.");
    }

    /// <summary>Reads a place scanned at a step: FROM takes a Location or Pallet label, TO a Location label (MM-BR-923).</summary>
    /// <exception cref="ApiProblemException">422 MM-E-923, Common-E-002, Common-E-005.</exception>
    public async Task<StockTransferPlaceDto> ScanPlaceAsync(string value, string step, CancellationToken cancellationToken)
    {
        var uri = $"{StockTransferRoutes.ScanPlace}?value={Uri.EscapeDataString(value)}&step={Uri.EscapeDataString(step)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<StockTransferPlaceDto>(cancellationToken)
            ?? throw new InvalidOperationException("The stock transfer API returned no place.");
    }

    /// <summary>Saves a transfer; MovType null is LT inside the sending warehouse and TR to another (MM-BR-922).</summary>
    /// <exception cref="ApiProblemException">422 with the transfer's checks (MM-E-001, MM-E-705, MM-E-715, MM-E-912, …); 403 without write access.</exception>
    public async Task<StockTransferDto> CreateAsync(SaveStockTransferRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, StockTransferRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<StockTransferDto>(cancellationToken)
            ?? throw new InvalidOperationException("The stock transfer API returned no transfer.");
    }

    /// <summary>Reverses the transfer and saves the request under its number (MM-BR-707). UpdatedAt is required.</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006; 409 Common-E-004; 422 as on create and MM-E-002 for a closed month.</exception>
    public async Task<StockTransferDto> UpdateAsync(long id, SaveStockTransferRequest request, CancellationToken cancellationToken)
    {
        var uri = string.Create(CultureInfo.InvariantCulture, $"{StockTransferRoutes.Base}/{id}");
        using var message = new HttpRequestMessage(HttpMethod.Put, uri) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<StockTransferDto>(cancellationToken)
            ?? throw new InvalidOperationException("The stock transfer API returned no transfer.");
    }

    /// <summary>Reverses and deletes the transfer (MM-BR-707).</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006; 409 Common-E-004; 422 MM-E-002 and the inventory checks.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var uri = string.Create(CultureInfo.InvariantCulture,
            $"{StockTransferRoutes.Base}/{id}?updatedAt={Uri.EscapeDataString(updatedAt.ToString("O", CultureInfo.InvariantCulture))}");
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Delete, uri), cancellationToken);
    }
}
