using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.ApPayments;
using QuroErp.Contracts.Mm.ApPayments;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.ApPayments;

/// <summary>
/// AP payments (MM-UC-020). Reading needs the payment screen and changes need Full Access on it, checked by the screen path
/// policy (BC-BR-214). Writes answer 409 Common-E-004 when updatedAt is stale.
/// </summary>
[ApiController, Route(ApPaymentRoutes.Base)]
public sealed class ApPaymentController(ApPaymentService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.ApPayment;

    /// <summary>Newest first, at most 200 rows.</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<ApPaymentSummaryDto>> Search([FromQuery] ApPaymentSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header and lines with each invoice's balance. 404 Common-E-006.</summary>
    [HttpGet("{id:long}"), Authorize(Policy = Screen)]
    public Task<ApPaymentDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>
    /// Supplier invoices and Debit Memos of the vendor (and currency) with a balance, by due date, without the invoices of
    /// excludePaymentId (MM-BR-961).
    /// </summary>
    [HttpGet(ApPaymentRoutes.OpenInvoices), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<OpenSupplierInvoiceDto>> OpenInvoices(
        [FromQuery] long vendorId, [FromQuery] string? currencyCode, [FromQuery] long? excludePaymentId, CancellationToken cancellationToken) =>
        service.OpenInvoicesAsync(vendorId, currencyCode, excludePaymentId, cancellationToken);

    /// <summary>
    /// 201 with the new payment and its CP number; the invoices' balances go down. 422 MM-E-952, 953, 954, 955, 957, 958, 964,
    /// Common-E-006, BC-E-412, BC-E-423, SD-E-907.
    /// </summary>
    [HttpPost, Authorize(Policy = Screen)]
    public async Task<ActionResult<ApPaymentDto>> Create(SaveApPaymentRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>200 with the saved payment. 422 MM-E-956 for a changed saved line, MM-E-966 for another vendor; as on POST.</summary>
    [HttpPut("{id:long}"), Authorize(Policy = Screen)]
    public Task<ApPaymentDto> Update(long id, SaveApPaymentRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>204; every line gives its amount back to its invoice (MM-BR-959).</summary>
    [HttpDelete("{id:long}"), Authorize(Policy = Screen)]
    public async Task<IActionResult> Delete(long id, [FromQuery] DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, updatedAt, User.Identity!.Name!, cancellationToken);
        return NoContent();
    }
}
