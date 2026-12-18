using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Contracts.Common;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.SupplierInvoices;
using QuroErp.Contracts.Mm.SupplierInvoices;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.SupplierInvoices;

/// <summary>
/// Supplier invoices (MM-UC-032). Reading needs the supplier invoice screen and changes need Full Access on it, checked by the
/// screen path policy (BC-BR-214). Writes answer 409 Common-E-004 when updatedAt is stale.
/// </summary>
[ApiController, Route(SupplierInvoiceRoutes.Base)]
public sealed class SupplierInvoiceController(SupplierInvoiceService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.SupplierInvoice;

    /// <summary>Newest first, at most 200 rows.</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SupplierInvoiceSummaryDto>> Search([FromQuery] SupplierInvoiceSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header and lines with each line's price variance. 404 Common-E-006.</summary>
    [HttpGet("{id:long}"), Authorize(Policy = Screen)]
    public Task<SupplierInvoiceDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>Receipt lines of the vendor (and currency) with open qty above 0, without the lines of excludeInvoiceId (MM-BR-763).</summary>
    [HttpGet(SupplierInvoiceRoutes.OpenReceiptLines), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<OpenReceiptLineDto>> OpenReceiptLines(
        [FromQuery] long vendorId, [FromQuery] string? currencyCode, [FromQuery] long? excludeInvoiceId, CancellationToken cancellationToken) =>
        service.OpenReceiptLinesAsync(vendorId, currencyCode, excludeInvoiceId, cancellationToken);

    /// <summary>
    /// 201 with the new invoice and its VI number; price variances are posted. 422 MM-E-751, 753, 754, 764, Common-E-005/006,
    /// BC-E-412, BC-E-423, SD-E-907; 422 MM-W-754 with confirmField confirmPriceDifference (MM-BR-754).
    /// </summary>
    [HttpPost, Authorize(Policy = Screen)]
    public async Task<ActionResult<SupplierInvoiceDto>> Create(SaveSupplierInvoiceRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>200 with the saved invoice. 422 MM-E-760 when paid or a saved line changed, MM-E-762 for a Debit Memo; as on POST.</summary>
    [HttpPut("{id:long}"), Authorize(Policy = Screen)]
    public Task<SupplierInvoiceDto> Update(long id, SaveSupplierInvoiceRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>
    /// 200 with the confirmed invoice (document-state.md 3, BC-BR-605): the draft goes through every check of a screen save, then
    /// adds the receipt invoiced qty and posts its price variances, writes its posting event and becomes CF in one transaction. 409 BC-E-601 when it is confirmed already, Common-E-004 for another
    /// version; the checks of a new invoice with their codes; 422 MM-W-754 with confirmField confirmPriceDifference. Full Access on the screen (BC-BR-609).
    /// </summary>
    [HttpPost("{id:long}/" + DocumentConfirmRoutes.Confirm), Authorize(Policy = Screen)]
    public Task<SupplierInvoiceDto> Confirm(long id, ConfirmSupplierInvoiceRequest request, CancellationToken cancellationToken) =>
        service.ConfirmAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>
    /// 200 with one result per item (BC-BR-606): each invoice is confirmed in its own transaction, so one that fails stays a draft and
    /// the others are confirmed. Without confirmWarnings a invoice with a warning to answer stays a draft and returns it in warnings.
    /// 400 BC-E-605 above 200 items. Full Access on the screen (BC-BR-609).
    /// </summary>
    [HttpPost(DocumentConfirmRoutes.Confirm), Authorize(Policy = Screen)]
    public Task<ConfirmDocumentsResponse> ConfirmMany(ConfirmDocumentsRequest request, CancellationToken cancellationToken) =>
        service.ConfirmManyAsync(request, User.Identity!.Name!, cancellationToken);

    /// <summary>
    /// 200 with the invoice as a draft again (document-state.md 4, BC-BR-607, BC-BR-608): its stock, quantities and balance are taken
    /// back, a reversal posting event is written and it becomes DR in one transaction. 409 BC-E-602 for a draft, Common-E-004 for
    /// another version; 422 BC-E-603 (args: next document type, number) with the payment that clears it; MM-E-002 for a closed month; MM-E-762 for a Debit Memo. Full Access on the screen (BC-BR-609).
    /// </summary>
    [HttpPost("{id:long}/" + DocumentConfirmRoutes.Unconfirm), Authorize(Policy = Screen)]
    public Task<SupplierInvoiceDto> Unconfirm(long id, UnconfirmDocumentRequest request, CancellationToken cancellationToken) =>
        service.UnconfirmAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>204; invoiced qty and price variances are taken back. 422 MM-E-760 when paid, MM-E-762 for a Debit Memo.</summary>
    [HttpDelete("{id:long}"), Authorize(Policy = Screen)]
    public async Task<IActionResult> Delete(long id, [FromQuery] DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, updatedAt, User.Identity!.Name!, cancellationToken);
        return NoContent();
    }
}
