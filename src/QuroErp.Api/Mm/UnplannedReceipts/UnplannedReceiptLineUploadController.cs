using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.UnplannedReceipts;
using QuroErp.Contracts.Mm.UnplannedReceipts;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Mm.UnplannedReceipts;

namespace QuroErp.Api.Mm.UnplannedReceipts;

/// <summary>
/// Unplanned receipt line files (MM-UC-024), a window of the unplanned receipt screen: needs Full Access on that screen, checked
/// by the screen path policy (BC-BR-214).
/// </summary>
[ApiController]
public sealed class UnplannedReceiptLineUploadController(UnplannedReceiptLineUploadService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.UnplannedReceipt;

    /// <summary>
    /// Lines of a UTF-8 "item code,qty,amount" file with the header warehouse (MM-BR-209~211), or the error rows. Nothing is
    /// saved. 400 MM-E-209 for a file over 1 MB or 1,000 lines; 422 Common-E-005 without a warehouse, MM-E-710 for the
    /// consignment warehouse; 404 Common-E-006 for a warehouse that does not exist or is not in use.
    /// </summary>
    [HttpPost(UnplannedReceiptRoutes.Base + "/" + UnplannedReceiptRoutes.LineUploads), Authorize(Policy = Screen)]
    [RequestSizeLimit(2 * UnplannedReceiptLineFile.MaxBytes + 64 * 1024)]
    public async Task<UnplannedReceiptLineUploadResult> Upload(
        [FromQuery] UnplannedReceiptLineUploadQuery query, [FromForm(Name = UnplannedReceiptRoutes.LineUploadFormField)] IFormFile file,
        CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(file.OpenReadStream(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var text = await reader.ReadToEndAsync(cancellationToken);
        return await service.ReadAsync(query, text, file.Length, cancellationToken);
    }
}
