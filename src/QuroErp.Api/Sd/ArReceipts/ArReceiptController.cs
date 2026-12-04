using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.ArReceipts;
using QuroErp.Contracts.Sd.ArReceipts;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.ArReceipts;

/// <summary>
/// AR receipts (SD-UC-029). Reading needs the receipt screen and changes need Full Access on it, checked by the screen path
/// policy (BC-BR-214). Writes answer 409 Common-E-004 when updatedAt is stale.
/// </summary>
[ApiController, Route(ArReceiptRoutes.Base)]
public sealed class ArReceiptController(ArReceiptService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.ArReceipt;

    /// <summary>Newest first, at most 200 rows.</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<ArReceiptSummaryDto>> Search([FromQuery] ArReceiptSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header and lines with each invoice's balance. 404 Common-E-006.</summary>
    [HttpGet("{id:long}"), Authorize(Policy = Screen)]
    public Task<ArReceiptDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>
    /// Sales invoices of the customer (and currency) with a balance, by invoice date, without the invoices of excludeReceiptId
    /// (SD-BR-711, SD-BR-721).
    /// </summary>
    [HttpGet(ArReceiptRoutes.OpenInvoices), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<OpenSalesInvoiceDto>> OpenInvoices(
        [FromQuery] long customerId, [FromQuery] string? currencyCode, [FromQuery] long? excludeReceiptId, CancellationToken cancellationToken) =>
        service.OpenInvoicesAsync(customerId, currencyCode, excludeReceiptId, cancellationToken);

    /// <summary>
    /// 201 with the new receipt and its CR number; the invoices' balances go down. 422 SD-E-702, 703, 704, 705, 708, 721,
    /// Common-E-006, BC-E-412, BC-E-423, SD-E-907.
    /// </summary>
    [HttpPost, Authorize(Policy = Screen)]
    public async Task<ActionResult<ArReceiptDto>> Create(SaveArReceiptRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>200 with the saved receipt. 422 SD-E-706 for a changed saved line, SD-E-714 for another customer; as on POST.</summary>
    [HttpPut("{id:long}"), Authorize(Policy = Screen)]
    public Task<ArReceiptDto> Update(long id, SaveArReceiptRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>204; every line gives its amount and discount back to its invoice (SD-BR-709).</summary>
    [HttpDelete("{id:long}"), Authorize(Policy = Screen)]
    public async Task<IActionResult> Delete(long id, [FromQuery] DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, updatedAt, User.Identity!.Name!, cancellationToken);
        return NoContent();
    }
}
