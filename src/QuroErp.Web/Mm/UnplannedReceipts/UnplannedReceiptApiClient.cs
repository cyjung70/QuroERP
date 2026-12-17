using System.Globalization;
using System.Net.Http.Headers;
using QuroErp.Contracts.Mm.UnplannedReceipts;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Mm.UnplannedReceipts;

/// <summary>Unplanned receipt API client (api/mm/unplanned-receipts, MM-UC-005) and its line file upload (MM-UC-024).</summary>
public sealed class UnplannedReceiptApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Receipts that match the conditions, newest first (at most <see cref="UnplannedReceiptRoutes.MaxListSize"/>).</summary>
    public async Task<IReadOnlyList<UnplannedReceiptSummaryDto>> SearchAsync(UnplannedReceiptSearchQuery query, CancellationToken cancellationToken)
    {
        var parameters = new List<string>();
        Add(parameters, "urNo", query.UrNo?.Trim());
        Add(parameters, "warehouseId", query.WarehouseId?.ToString(CultureInfo.InvariantCulture));
        Add(parameters, "dept", query.Dept?.Trim());
        Add(parameters, "from", query.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "to", query.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var uri = parameters.Count == 0 ? UnplannedReceiptRoutes.Base : $"{UnplannedReceiptRoutes.Base}?{string.Join('&', parameters)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<UnplannedReceiptSummaryDto>>(cancellationToken) ?? [];
    }

    /// <summary>The receipt with exactly this number, or null.</summary>
    public async Task<UnplannedReceiptDto?> FindByNoAsync(string urNo, CancellationToken cancellationToken)
    {
        var number = urNo.Trim().ToUpperInvariant();
        var found = (await SearchAsync(new UnplannedReceiptSearchQuery { UrNo = number }, cancellationToken)).FirstOrDefault(r => r.UrNo == number);
        return found is null ? null : await GetAsync(found.Id, cancellationToken);
    }

    /// <exception cref="ApiProblemException">404 Common-E-006 when the receipt is gone.</exception>
    public async Task<UnplannedReceiptDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, ReceiptUri(id)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Numbers the receipt (MM-BR-208) and receives every line (MM-BR-204).</summary>
    /// <exception cref="ApiProblemException">422 MM-E-201~203, MM-E-710, the stock key checks (MM-E-713, 363, 352, 356).</exception>
    public async Task<UnplannedReceiptDto> CreateAsync(SaveUnplannedReceiptRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, UnplannedReceiptRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Changes the header, adds the new lines and takes back the left-out saved lines (MM-BR-204~206).</summary>
    /// <exception cref="ApiProblemException">409 Common-E-004; 422 MM-E-205, MM-E-206 and the stock checks of the reversal.</exception>
    public async Task<UnplannedReceiptDto> UpdateAsync(long id, SaveUnplannedReceiptRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, ReceiptUri(id)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Takes back every line and deletes the receipt (MM-BR-207).</summary>
    /// <exception cref="ApiProblemException">409 Common-E-004; 422 the stock checks, a closed month.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var uri = $"{ReceiptUri(id)}?updatedAt={Uri.EscapeDataString(updatedAt.ToString("O", CultureInfo.InvariantCulture))}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Delete, uri), cancellationToken);
    }

    /// <summary>
    /// Reads a line file ("item code,qty,amount") for the header warehouse: the lines to add to the grid, or the error rows and no
    /// lines (MM-BR-209, MM-BR-210). Nothing is saved (MM-BR-211).
    /// </summary>
    /// <exception cref="ApiProblemException">
    /// 400 MM-E-209 for a file over 1 MB or 1,000 lines; 422 Common-E-005 without a warehouse, MM-E-710 for the consignment warehouse;
    /// 404 Common-E-006 for a warehouse that does not exist or is not in use; 403 without Full Access on the unplanned receipt screen.
    /// </exception>
    public async Task<UnplannedReceiptLineUploadResult> UploadLinesAsync(
        long warehouseId, byte[] content, string fileName, CancellationToken cancellationToken)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        var uri = $"{UnplannedReceiptRoutes.Base}/{UnplannedReceiptRoutes.LineUploads}?warehouseId={warehouseId.ToString(CultureInfo.InvariantCulture)}";
        using var message = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new MultipartFormDataContent { { file, UnplannedReceiptRoutes.LineUploadFormField, fileName } },
        };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<UnplannedReceiptLineUploadResult>(cancellationToken)
               ?? throw new InvalidOperationException("Unplanned receipt API returned an empty line upload result.");
    }

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    private static string ReceiptUri(long id) => $"{UnplannedReceiptRoutes.Base}/{id.ToString(CultureInfo.InvariantCulture)}";

    private static async Task<UnplannedReceiptDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<UnplannedReceiptDto>(cancellationToken)
            ?? throw new InvalidOperationException("Unplanned receipt API returned an empty body.");
}
