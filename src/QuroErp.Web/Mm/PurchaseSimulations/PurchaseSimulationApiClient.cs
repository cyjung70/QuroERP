using System.Globalization;
using QuroErp.Contracts.Mm.PurchaseSimulations;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Mm.PurchaseSimulations;

/// <summary>Purchase simulation API client (api/mm/purchase-simulations, MM-UC-002).</summary>
public sealed class PurchaseSimulationApiClient(HttpClient http, AccessTokenProvider tokens)
{
    private const string Base = PurchaseSimulationRoutes.Base;

    /// <summary>The source list with the recommended order quantities (MM-BR-501~506).</summary>
    public async Task<IReadOnlyList<PurchaseSimulationSourceDto>> SourcesAsync(PurchaseSimulationSourceQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, SourceUri(PurchaseSimulationRoutes.Sources, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<PurchaseSimulationSourceDto>>(cancellationToken) ?? [];
    }

    /// <summary>The source rows with a recommended quantity above 0 as XLSX (MM-BR-509).</summary>
    public async Task<DownloadedFile> SourcesFileAsync(PurchaseSimulationSourceQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, SourceUri(PurchaseSimulationRoutes.SourcesXlsx, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "purchase-simulation.xlsx" : name);
    }

    /// <summary>Creates one draft purchase order with the lines (MM-BR-508, MM-BR-513).</summary>
    /// <exception cref="ApiProblemException">422 Common-E-005 without vendor or lines, MM-E-507, Common-E-006, the purchase order checks.</exception>
    public async Task<SimulationPurchaseOrderDto> CreatePurchaseOrderAsync(CreateSimulationPurchaseOrderRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{Base}/{PurchaseSimulationRoutes.PurchaseOrders}")
        {
            Content = JsonContent.Create(request),
        };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SimulationPurchaseOrderDto>(cancellationToken)
            ?? throw new InvalidOperationException("Purchase simulation API returned an empty body.");
    }

    /// <summary>Saved simulations, newest first (MM-BR-511).</summary>
    public async Task<IReadOnlyList<PurchaseSimulationSummaryDto>> SearchAsync(PurchaseSimulationSearchQuery query, CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        Add(parameters, "psNo", query.PsNo?.Trim().ToUpperInvariant());
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "remarks", query.Remarks?.Trim());
        var uri = parameters.Count == 0 ? Base : $"{Base}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<PurchaseSimulationSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>A saved simulation with its stored values (MM-BR-511).</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006.</exception>
    public async Task<PurchaseSimulationDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, SimulationUri(id)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Saves the lines as a new simulation (MM-BR-510).</summary>
    /// <exception cref="ApiProblemException">422 Common-E-005 without lines, MM-E-507, Common-E-006.</exception>
    public async Task<PurchaseSimulationDto> CreateAsync(SavePurchaseSimulationRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Changes the remarks and the order quantities; lines left out are deleted (MM-BR-512).</summary>
    /// <exception cref="ApiProblemException">422 MM-E-507, Common-E-006, 409 Common-E-004.</exception>
    public async Task<PurchaseSimulationDto> UpdateAsync(long id, UpdatePurchaseSimulationRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, SimulationUri(id)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    private static string SourceUri(string route, PurchaseSimulationSourceQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "itemClass", query.ItemClass);
        Add(parameters, "itemCd", query.ItemCd?.Trim().ToUpperInvariant());
        Add(parameters, "validFlag", query.ValidFlag);
        Add(parameters, "offset", query.Offset?.ToString(CultureInfo.InvariantCulture));
        var path = $"{Base}/{route}";
        return parameters.Count == 0 ? path : $"{path}?{string.Join('&', parameters)}";
    }

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    private static string SimulationUri(long id) => $"{Base}/{id.ToString(CultureInfo.InvariantCulture)}";

    private static async Task<PurchaseSimulationDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<PurchaseSimulationDto>(cancellationToken)
            ?? throw new InvalidOperationException("Purchase simulation API returned an empty body.");
}
