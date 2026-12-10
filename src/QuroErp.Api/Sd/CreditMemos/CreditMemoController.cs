using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Sd.CreditMemos;
using QuroErp.Contracts.Sd.CreditMemos;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.CreditMemos;

/// <summary>
/// Credit Memos for price adjustments (SD-UC-004). Reading needs the Credit Memo screen and changes need Full Access on it, checked
/// by the screen path policy (BC-BR-214). Writes answer 409 Common-E-004 when updatedAt is stale. Invoice ids answer 404 (SD-BR-120).
/// </summary>
[ApiController, Route(CreditMemoRoutes.Base)]
public sealed class CreditMemoController(CreditMemoService service, CreditMemoPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.CreditMemo;

    /// <summary>Newest first, at most 200 rows. customerName matches part of the customer's name, ignoring case.</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<CreditMemoSummaryDto>> Search([FromQuery] CreditMemoSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header and lines, qty and amounts positive (SD-BR-201). 404 Common-E-006.</summary>
    [HttpGet("{id:long}"), Authorize(Policy = Screen)]
    public Task<CreditMemoDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>
    /// 201 with a new Credit Memo and its number (SD-BR-206). 422 SD-E-004, 201, 202, 207, 215, SD-E-031, Common-E-002, Common-E-005,
    /// Common-E-006.
    /// </summary>
    [HttpPost, Authorize(Policy = Screen)]
    public async Task<ActionResult<CreditMemoDto>> Create(SaveCreditMemoRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>200 with the saved Credit Memo. 422 SD-E-203, SD-E-212, SD-E-213, SD-E-214 and the checks of a new one.</summary>
    [HttpPut("{id:long}"), Authorize(Policy = Screen)]
    public Task<CreditMemoDto> Update(long id, SaveCreditMemoRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>204. 422 SD-E-203, SD-E-214.</summary>
    [HttpDelete("{id:long}"), Authorize(Policy = Screen)]
    public async Task<IActionResult> Delete(long id, [FromQuery] DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, updatedAt, User.Identity!.Name!, cancellationToken);
        return NoContent();
    }

    /// <summary>The Credit Memo as PDF in the request language. 404 Common-E-006.</summary>
    [HttpGet("{id:long}/" + CreditMemoRoutes.PrintCreditMemo), Authorize(Policy = Screen)]
    public async Task<IActionResult> PrintCreditMemo(long id, CancellationToken cancellationToken) =>
        Pdf(await print.CreditMemoPdfAsync(id, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>The KR amended tax invoice as PDF (SD-BR-232). 422 SD-E-134; 404 for a company outside KR.</summary>
    [HttpGet("{id:long}/" + CreditMemoRoutes.PrintTaxInvoice), Authorize(Policy = Screen)]
    public async Task<IActionResult> PrintTaxInvoice(long id, CancellationToken cancellationToken) =>
        Pdf(await print.TaxInvoicePdfAsync(id, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Pdf(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
