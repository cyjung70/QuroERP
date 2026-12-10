using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.Quotations;
using QuroErp.Contracts.Sd.Quotations;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.Quotations;

/// <summary>
/// Quotations (SD-UC-053). Reading needs the quotation screen and changes need Full Access on it, checked by the screen path policy
/// (BC-BR-214). Writes answer 409 Common-E-004 when updatedAt is stale.
/// </summary>
[ApiController, Route(QuotationRoutes.Base)]
public sealed class QuotationController(QuotationService service, QuotationPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.Quotation;

    /// <summary>Newest first, at most 200 rows, with the visible status (SD-BR-654).</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<QuotationSummaryDto>> Search([FromQuery] QuotationSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header and lines with the converted quantity of each line. 404 Common-E-006.</summary>
    [HttpGet("{id:long}"), Authorize(Policy = Screen)]
    public Task<QuotationDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>201 with a new OP quotation and its number (SD-BR-651~653). 422 SD-E-653, the sales order line errors, Common-E-005/006.</summary>
    [HttpPost, Authorize(Policy = Screen)]
    public async Task<ActionResult<QuotationDto>> Create(SaveQuotationRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>200 with the saved quotation. 422 SD-E-656 when it is not OP or EX or a converted line would change (SD-BR-656).</summary>
    [HttpPut("{id:long}"), Authorize(Policy = Screen)]
    public Task<QuotationDto> Update(long id, SaveQuotationRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>204. 422 SD-E-656 when it is not OP or EX or has converted lines.</summary>
    [HttpDelete("{id:long}"), Authorize(Policy = Screen)]
    public async Task<IActionResult> Delete(long id, [FromQuery] DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, updatedAt, cancellationToken);
        return NoContent();
    }

    /// <summary>200 with the lost quotation (SD-BR-655). 422 SD-E-655 for a CV or LO quotation, Common-E-005 without a reason.</summary>
    [HttpPost("{id:long}/" + QuotationRoutes.Lost), Authorize(Policy = Screen)]
    public Task<QuotationDto> Lost(long id, MarkQuotationLostRequest request, CancellationToken cancellationToken) =>
        service.MarkLostAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>200 with the reopened quotation (SD-BR-655). 422 SD-E-655 when it is not lost.</summary>
    [HttpPost("{id:long}/" + QuotationRoutes.Reopen), Authorize(Policy = Screen)]
    public Task<QuotationDto> Reopen(long id, ReopenQuotationRequest request, CancellationToken cancellationToken) =>
        service.ReopenAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>The quotation form as PDF in the request language (SD-BR-659). 404 Common-E-006.</summary>
    [HttpGet("{id:long}/" + QuotationRoutes.Print), Authorize(Policy = Screen)]
    public async Task<IActionResult> Print(long id, CancellationToken cancellationToken)
    {
        var file = await print.QuotationPdfAsync(id, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
