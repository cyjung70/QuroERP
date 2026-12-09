using System.Globalization;
using System.Net.Http.Headers;
using QuroErp.Contracts.Mm.UnplannedReceipts;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Mm.UnplannedReceipts;

/// <summary>Unplanned receipt API client (api/mm/unplanned-receipts): for now the line file upload (MM-UC-024).</summary>
public sealed class UnplannedReceiptApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>
    /// Reads a line file ("item code,qty,amount") for the header warehouse: the lines to add to the grid, or the error rows and no
    /// lines (MM-BR-209, MM-BR-210). Nothing is saved (MM-BR-211).
    /// </summary>
    /// <exception cref="ApiProblemException">
    /// 422 MM-E-209 for a file over 1 MB or 1,000 lines, Common-E-005 without a warehouse, MM-E-710 for the consignment warehouse;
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
}
