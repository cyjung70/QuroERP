using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Contracts.Common;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Sd.Shipments;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.Shipments;

/// <summary>
/// Shipments (SD-UC-051). Reading needs the shipment screen and changes need Full Access on it, checked by the screen path policy
/// (BC-BR-214). Writes answer 409 Common-E-004 when updatedAt is stale.
/// </summary>
[ApiController, Route(ShipmentRoutes.Base)]
public sealed class ShipmentController(ShipmentService service, ShipmentPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.Shipment;

    /// <summary>Newest first, at most 200 rows.</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<ShipmentSummaryDto>> Search([FromQuery] ShipmentSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header and lines. 404 Common-E-006.</summary>
    [HttpGet("{id:long}"), Authorize(Policy = Screen)]
    public Task<ShipmentDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>
    /// 201 with a new shipment and its number (SD-BR-164). draft: true saves a draft without stock, invoice or posting event
    /// (BC-BR-601~604); a line of a draft order is 422 BC-E-604; stock is issued from the lines' Locations and Lots, Kit components in
    /// FIFO order, and Pallet lines close their Pallets; a SHIP_AND_BILL shipment makes its invoice (SD-BR-163, SD-BR-167,
    /// SD-BR-518, MM-BR-913). 422 SD-E-161, 162, 114, 170, 174, 175, 518, MM-E-913, the inventory checks, Common-E-005/006; 422
    /// SD-W-309 with confirmField (SD-BR-309). 400 with "errors" for an empty ship-to zip code (Validation.Required, BC-BR-683); a new
    /// shipment whose ship-to is all empty takes its order's, else the customer's.
    /// </summary>
    [HttpPost, Authorize(Policy = Screen)]
    public async Task<ActionResult<ShipmentDto>> Create(SaveShipmentRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>200 with the saved shipment. 422 SD-E-104, SD-E-107, SD-E-168, SD-E-023 and the checks of a new shipment.</summary>
    [HttpPut("{id:long}"), Authorize(Policy = Screen)]
    public Task<ShipmentDto> Update(long id, SaveShipmentRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>200 with the void shipment (SD-BR-169, SD-BR-177). 422 SD-E-104, SD-E-168. 409 BC-E-602 for a draft (delete it instead).</summary>
    [HttpPost("{id:long}/" + ShipmentRoutes.Void), Authorize(Policy = Screen)]
    public Task<ShipmentDto> Void(long id, VoidShipmentRequest request, CancellationToken cancellationToken) =>
        service.VoidAsync(id, request.UpdatedAt, User.Identity!.Name!, cancellationToken);

    /// <summary>
    /// 204: deletes a draft shipment with its lines (document-state.md 2). 409 BC-E-601 for a confirmed shipment, which is voided
    /// instead.
    /// </summary>
    [HttpDelete("{id:long}"), Authorize(Policy = Screen)]
    public async Task<IActionResult> Delete(long id, [FromQuery] DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, updatedAt, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// 200 with the confirmed shipment (document-state.md 3, BC-BR-605): the draft goes through every check of a screen save, then
    /// issues its stock, takes the order qty and makes a SHIP_AND_BILL invoice, writes its posting events and becomes CF in one transaction. 409 BC-E-601 when it is confirmed already, Common-E-004 for another
    /// version; the checks of a new shipment with their codes; 422 SD-W-309 with confirmField confirmCreditLimit. Full Access on the screen (BC-BR-609).
    /// </summary>
    [HttpPost("{id:long}/" + DocumentConfirmRoutes.Confirm), Authorize(Policy = Screen)]
    public Task<ShipmentDto> Confirm(long id, ConfirmShipmentRequest request, CancellationToken cancellationToken) =>
        service.ConfirmAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>
    /// 200 with one result per item (BC-BR-606): each shipment is confirmed in its own transaction, so one that fails stays a draft and
    /// the others are confirmed. Without confirmWarnings a shipment with a warning to answer stays a draft and returns it in warnings.
    /// 400 BC-E-605 above 200 items. Full Access on the screen (BC-BR-609).
    /// </summary>
    [HttpPost(DocumentConfirmRoutes.Confirm), Authorize(Policy = Screen)]
    public Task<ConfirmDocumentsResponse> ConfirmMany(ConfirmDocumentsRequest request, CancellationToken cancellationToken) =>
        service.ConfirmManyAsync(request, User.Identity!.Name!, cancellationToken);

    /// <summary>
    /// 200 with the shipment as a draft again (document-state.md 4, BC-BR-607, BC-BR-608): its stock, quantities and balance are taken
    /// back, a reversal posting event is written and it becomes DR in one transaction. 409 BC-E-602 for a draft, Common-E-004 for
    /// another version; 422 BC-E-603 (args: next document type, number) with the sales invoice that bills it; MM-E-002 for a closed month; SD-E-561, SD-E-104; the stock checks of the reversal. Full Access on the screen (BC-BR-609).
    /// </summary>
    [HttpPost("{id:long}/" + DocumentConfirmRoutes.Unconfirm), Authorize(Policy = Screen)]
    public Task<ShipmentDto> Unconfirm(long id, UnconfirmDocumentRequest request, CancellationToken cancellationToken) =>
        service.UnconfirmAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>
    /// Orders with lines left to ship (SD-BR-172): of the customer, or the order with soNo for the PDA (MM-BR-921). itemId keeps the
    /// order's lines of a scanned item. 400 Common-E-005 without customerId or soNo; 422 MM-E-923 for an unknown order, one with
    /// nothing left to ship or an item with no line left on it (MM-BR-923), SD-E-172 for a closed (CL) order, SD-E-174 for a
    /// BILL_THEN_SHIP order, Common-E-006 for an order of another customer.
    /// </summary>
    [HttpGet(ShipmentRoutes.OpenOrderLines), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<OpenSalesOrderDto>> OpenOrderLines(
        [FromQuery] long? customerId, [FromQuery] string? soNo, [FromQuery] long? itemId, CancellationToken cancellationToken) =>
        service.OpenOrderLinesAsync(customerId, soNo, itemId, cancellationToken);

    /// <summary>SHIP_THEN_BILL lines of the customer in this currency left to bill (SD-BR-115), for the invoice screen.</summary>
    [HttpGet(ShipmentRoutes.UnbilledLines), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<UnbilledShipmentLineDto>> UnbilledLines(
        [FromQuery] long customerId, [FromQuery] string currencyCode, CancellationToken cancellationToken) =>
        service.UnbilledLinesAsync(customerId, currencyCode, cancellationToken);

    /// <summary>
    /// BILL_THEN_SHIP invoice lines left to ship (SD-BR-175): of the customer, or of the invoice with dnNo for the PDA (MM-BR-921).
    /// itemId keeps the invoice's lines of a scanned item. 400 Common-E-005 without customerId or dnNo; 422 MM-E-923 for an unknown
    /// invoice, one with nothing left to ship or an item with no line left on it (MM-BR-923), SD-E-175 for an invoice that is void
    /// or not BILL_THEN_SHIP, Common-E-006 for an invoice of another customer.
    /// </summary>
    [HttpGet(ShipmentRoutes.UnshippedInvoiceLines), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<UnshippedInvoiceLineDto>> UnshippedInvoiceLines(
        [FromQuery] long? customerId, [FromQuery] string? dnNo, [FromQuery] long? itemId, CancellationToken cancellationToken) =>
        service.UnshippedInvoiceLinesAsync(customerId, dnNo, itemId, cancellationToken);

    /// <summary>
    /// The warehouse's ACTIVE Pallets a line can ship whole (MM-BR-913), by Pallet number start or item, in number order, at most
    /// 200. 422 Common-E-005 without warehouseId.
    /// </summary>
    [HttpGet(ShipmentRoutes.Pallets), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<ShipmentPalletDto>> Pallets([FromQuery] ShipmentPalletQuery query, CancellationToken cancellationToken) =>
        service.PalletsAsync(query, cancellationToken);

    /// <summary>The delivery note as PDF in the request language. 404 Common-E-006.</summary>
    [HttpGet("{id:long}/" + ShipmentRoutes.Print), Authorize(Policy = Screen)]
    public async Task<IActionResult> Print(long id, CancellationToken cancellationToken)
    {
        var file = await print.DeliveryNotePdfAsync(id, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
