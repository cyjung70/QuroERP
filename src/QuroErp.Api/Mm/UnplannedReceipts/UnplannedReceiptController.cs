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
/// Unplanned receipts (MM-UC-005). Any signed-in user can read; changes and the line file need Full Access on the unplanned receipt
/// screen, checked by the screen path policy (BC-BR-214).
/// </summary>
[ApiController]
public sealed class UnplannedReceiptController(UnplannedReceiptService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.UnplannedReceipt;

    /// <summary>Newest first, at most 1000 rows.</summary>
    [HttpGet(UnplannedReceiptRoutes.Base), Authorize]
    public Task<IReadOnlyList<UnplannedReceiptSummaryDto>> Search(
        [FromQuery] UnplannedReceiptSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header and lines. 404 Common-E-006.</summary>
    [HttpGet(UnplannedReceiptRoutes.ById), Authorize]
    public Task<UnplannedReceiptDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>
    /// 201: numbers the receipt (MM-BR-208) and receives every line (MM-BR-204). 422 Common-E-005/002, MM-E-201, 202, 203, 710,
    /// BC-E-423, MM-E-002 and the stock key checks (MM-E-713, 363, 352, 356).
    /// </summary>
    [HttpPost(UnplannedReceiptRoutes.Base), Authorize(Policy = Screen)]
    public async Task<ActionResult<UnplannedReceiptDto>> Create(SaveUnplannedReceiptRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>
    /// Changes the header, adds lines and takes back the deleted ones (MM-BR-204~206). 404 Common-E-006; 409 Common-E-004 when stale;
    /// 422 as on create, MM-E-205, MM-E-206 and the stock checks of the reversal (MM-E-001, 009, 010, 356, 714).
    /// </summary>
    [HttpPut(UnplannedReceiptRoutes.ById), Authorize(Policy = Screen)]
    public Task<UnplannedReceiptDto> Update(long id, SaveUnplannedReceiptRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>204: takes back every line and deletes the receipt (MM-BR-207). 404 Common-E-006; 409 Common-E-004; 422 MM-E-002, the stock checks.</summary>
    [HttpDelete(UnplannedReceiptRoutes.ById), Authorize(Policy = Screen)]
    public async Task<IActionResult> Delete(long id, [FromQuery] DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, updatedAt, User.Identity!.Name!, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Lines of a UTF-8 line file (MM-BR-209~211), or the error rows. Nothing is saved. 422 MM-E-209 for a file over 1 MB or 1,000
    /// lines.
    /// </summary>
    [HttpPost(UnplannedReceiptRoutes.LineFile), Authorize(Policy = Screen)]
    [RequestSizeLimit(2 * UnplannedReceiptLineFile.MaxBytes + 64 * 1024)]
    public async Task<UnplannedReceiptLineFileResult> LineFile(
        [FromQuery] UnplannedReceiptLineFileQuery query, [FromForm(Name = UnplannedReceiptRoutes.LineFileFormField)] IFormFile file,
        CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(file.OpenReadStream(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var text = await reader.ReadToEndAsync(cancellationToken);
        return await service.ReadLineFileAsync(query, text, file.Length, cancellationToken);
    }
}
