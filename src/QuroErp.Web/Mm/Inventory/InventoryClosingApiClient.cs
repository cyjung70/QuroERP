using System.Globalization;
using QuroErp.Contracts.Mm.Inventory;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Mm.Inventory;

/// <summary>Inventory month closing API client (api/mm/inventory-closing, api/mm/cost-adjustments, MM-UC-008).</summary>
public sealed class InventoryClosingApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The last closed month, the next target month, the DRAFT and the edit setting (MM-BR-406, MM-BR-416).</summary>
    public async Task<InventoryClosingDto> GetAsync(CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, InventoryClosingRoutes.Base), cancellationToken);
        return await response.Content.ReadFromJsonAsync<InventoryClosingDto>(cancellationToken)
               ?? throw new InvalidOperationException("Inventory closing API returned an empty body.");
    }

    /// <summary>Calculates the target month into a new DRAFT cost adjustment (MM-BR-416).</summary>
    /// <exception cref="ApiProblemException">409 Common-E-004 not the target month; 422 MM-E-401, MM-E-402, MM-E-407, MM-E-408.</exception>
    public Task<CalculateClosingResult> CalculateAsync(CalculateClosingRequest request, CancellationToken cancellationToken) =>
        PostAsync<CalculateClosingResult>(InventoryClosingRoutes.Calculate, request, cancellationToken);

    /// <summary>Confirms the DRAFT and closes the month (MM-BR-418).</summary>
    /// <exception cref="ApiProblemException">409 MM-E-418 changed since the calculation, MM-E-419, Common-E-004; 422 MM-E-402·407·408.</exception>
    public Task<CloseInventoryResult> CloseAsync(CloseInventoryRequest request, CancellationToken cancellationToken) =>
        PostAsync<CloseInventoryResult>(InventoryClosingRoutes.Close, request, cancellationToken);

    /// <summary>Reopens the last closed month (MM-BR-403); needs Full Access on the closing cancel screen (MM-BR-415).</summary>
    /// <exception cref="ApiProblemException">403 without that access; 409 Common-E-004 no closed month or not the last one.</exception>
    public Task<CancelClosingResult> CancelAsync(CancelClosingRequest request, CancellationToken cancellationToken) =>
        PostAsync<CancelClosingResult>(InventoryClosingRoutes.Cancel, request, cancellationToken);

    /// <summary>Cost adjustments, newest first; both conditions are optional.</summary>
    public async Task<IReadOnlyList<CostAdjustmentSummaryDto>> SearchAsync(CostAdjustmentSearchQuery query, CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        if (!string.IsNullOrWhiteSpace(query.YearMonth))
        {
            parameters.Add($"yearMonth={Uri.EscapeDataString(query.YearMonth.Trim())}");
        }
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            parameters.Add($"status={Uri.EscapeDataString(query.Status)}");
        }
        var uri = parameters.Count == 0
            ? InventoryClosingRoutes.CostAdjustments
            : $"{InventoryClosingRoutes.CostAdjustments}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<CostAdjustmentSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>One cost adjustment with its lines (MM-BR-417).</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006.</exception>
    public async Task<CostAdjustmentDto> GetCostAdjustmentAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, CostAdjustmentUri(id)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<CostAdjustmentDto>(cancellationToken)
               ?? throw new InvalidOperationException("Inventory closing API returned an empty cost adjustment.");
    }

    /// <summary>Edits the adjustment amount and reason of a DRAFT line (MM-BR-420, MM-BR-421).</summary>
    /// <exception cref="ApiProblemException">409 MM-E-419, Common-E-004; 422 MM-E-420, MM-E-421, MM-E-422.</exception>
    public async Task<CostAdjustmentLineDto> UpdateLineAsync(
        long id, long lineId, UpdateCostAdjustmentLineRequest request, CancellationToken cancellationToken)
    {
        var uri = $"{CostAdjustmentUri(id)}/lines/{lineId.ToString(CultureInfo.InvariantCulture)}";
        using var message = new HttpRequestMessage(HttpMethod.Put, uri) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<CostAdjustmentLineDto>(cancellationToken)
               ?? throw new InvalidOperationException("Inventory closing API returned an empty line.");
    }

    private async Task<T> PostAsync<T>(string uri, object request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
               ?? throw new InvalidOperationException("Inventory closing API returned an empty body.");
    }

    private static string CostAdjustmentUri(long id) =>
        $"{InventoryClosingRoutes.CostAdjustments}/{id.ToString(CultureInfo.InvariantCulture)}";
}
