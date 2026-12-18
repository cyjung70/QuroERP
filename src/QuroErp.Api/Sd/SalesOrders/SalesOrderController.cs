using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Contracts.Common;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Api.Sd.SalesOrders;

/// <summary>
/// Sales orders (SD-UC-002). Reading needs the sales order screen and changes need Full Access on it, checked by the screen path
/// policy (BC-BR-214). Writes answer 409 Common-E-004 when updatedAt is stale.
/// </summary>
[ApiController, Route(SalesOrderRoutes.Base)]
public sealed class SalesOrderController(SalesOrderService service, SalesOrderPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.SalesOrder;

    /// <summary>Newest first, at most 200 rows.</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesOrderSummaryDto>> Search([FromQuery] SalesOrderSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header and lines. 404 Common-E-006.</summary>
    [HttpGet("{id:long}"), Authorize(Policy = Screen)]
    public Task<SalesOrderDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>
    /// 201 with a new SO order and its number (SD-BR-006). 422 SD-E-001~404, Common-E-005/006, BC-E-412; 422 SD-W-009, SD-W-010
    /// or SD-W-309 with confirmField when a save question is not answered (SD-BR-009, SD-BR-010, SD-BR-309).
    /// </summary>
    [HttpPost, Authorize(Policy = Screen)]
    public async Task<ActionResult<SalesOrderDto>> Create(SaveSalesOrderRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, AppUserId(), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>
    /// 200 with the saved order. 422 SD-E-003 when it is not SO, SD-E-023 for another customer; 409 SD-E-035 (SD-BR-035). New lines
    /// with a cartItemId delete that cart line of the signed-in user in the same transaction (SD-BR-011).
    /// </summary>
    [HttpPut("{id:long}"), Authorize(Policy = Screen)]
    public Task<SalesOrderDto> Update(long id, SaveSalesOrderRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, User.Identity!.Name!, AppUserId(), cancellationToken);

    /// <summary>
    /// 200 with the confirmed order (document-state.md 3, BC-BR-605): the draft goes through every check of a screen save, then
    /// counts its quotation lines' converted qty, writes no posting event (a sales order has none) and becomes CF in one transaction. 409 BC-E-601 when it is confirmed already, Common-E-004 for another
    /// version; the checks of a new order with their codes; 422 SD-W-309 with confirmField confirmCreditLimit. Full Access on the screen (BC-BR-609).
    /// </summary>
    [HttpPost("{id:long}/" + DocumentConfirmRoutes.Confirm), Authorize(Policy = Screen)]
    public Task<SalesOrderDto> Confirm(long id, ConfirmSalesOrderRequest request, CancellationToken cancellationToken) =>
        service.ConfirmAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>
    /// 200 with one result per item (BC-BR-606): each order is confirmed in its own transaction, so one that fails stays a draft and
    /// the others are confirmed. Without confirmWarnings a order with a warning to answer stays a draft and returns it in warnings.
    /// 400 BC-E-605 above 200 items. Full Access on the screen (BC-BR-609).
    /// </summary>
    [HttpPost(DocumentConfirmRoutes.Confirm), Authorize(Policy = Screen)]
    public Task<ConfirmDocumentsResponse> ConfirmMany(ConfirmDocumentsRequest request, CancellationToken cancellationToken) =>
        service.ConfirmManyAsync(request, User.Identity!.Name!, cancellationToken);

    /// <summary>
    /// 200 with the order as a draft again (document-state.md 4, BC-BR-607, BC-BR-608): its stock, quantities and balance are taken
    /// back, a reversal posting event is written and it becomes DR in one transaction. 409 BC-E-602 for a draft, Common-E-004 for
    /// another version; 422 BC-E-603 (args: next document type, number) with the shipment (drafts included) or invoice that follows it; MM-E-002 for a closed month. Full Access on the screen (BC-BR-609).
    /// </summary>
    [HttpPost("{id:long}/" + DocumentConfirmRoutes.Unconfirm), Authorize(Policy = Screen)]
    public Task<SalesOrderDto> Unconfirm(long id, UnconfirmDocumentRequest request, CancellationToken cancellationToken) =>
        service.UnconfirmAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>204. 422 SD-E-003 when it is not SO or has a shipment or invoice.</summary>
    [HttpDelete("{id:long}"), Authorize(Policy = Screen)]
    public async Task<IActionResult> Delete(long id, [FromQuery] DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, updatedAt, cancellationToken);
        return NoContent();
    }

    /// <summary>The values of a new line (SD-BR-016, 033, 401, 405). 404 Common-E-006; 422 MM-E-809 for an item not in use.</summary>
    [HttpGet(SalesOrderRoutes.LineDefaults), Authorize(Policy = Screen)]
    public Task<SalesOrderLineDefaultsDto> LineDefaults([FromQuery] SalesOrderLineDefaultsQuery query, CancellationToken cancellationToken) =>
        service.GetLineDefaultsAsync(query, cancellationToken);

    /// <summary>
    /// Quotation lines the order can take (SD-BR-657): OP quotations of the customer in the currency with quantity left, with their
    /// price, discount and tax code. 422 Common-E-005 without currencyCode.
    /// </summary>
    [HttpGet(SalesOrderRoutes.OpenQuotationLines), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<OpenQuotationLineDto>> OpenQuotationLines(
        [FromQuery] SalesOrderOpenQuotationLinesQuery query, CancellationToken cancellationToken) =>
        service.GetOpenQuotationLinesAsync(query, cancellationToken);

    /// <summary>
    /// The signed-in user's cart lines as new order lines (SD-UC-002 basic flow 4, SD-BR-601), and the lines skipped. Nothing is
    /// saved. 422 Common-E-002 for a cartNo that is not a CART_NO code; 404 Common-E-006 for an unknown customer; 403 for a request
    /// without a signed-in user (an API key has no cart).
    /// </summary>
    [HttpGet(SalesOrderRoutes.CartLines), Authorize(Policy = Screen)]
    public async Task<ActionResult<SalesOrderCartLinesResult>> CartLines(
        [FromQuery] SalesOrderCartLinesQuery query, CancellationToken cancellationToken) =>
        AppUserId() is { } appUserId ? await service.GetCartLinesAsync(appUserId, query, cancellationToken) : Forbid();

    /// <summary>The discount codes a line can take, with their rates (SD-BR-404).</summary>
    [HttpGet(SalesOrderRoutes.DiscountRates), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesOrderDiscountRateDto>> DiscountRates(CancellationToken cancellationToken) =>
        service.GetDiscountRatesAsync(cancellationToken);

    /// <summary>
    /// Lines of a UTF-8 line or barcode file (SD-BR-017~022), or the error rows. Nothing is saved. 422 SD-E-017 for a file over
    /// 1 MB or 1,000 lines.
    /// </summary>
    [HttpPost(SalesOrderRoutes.LineFile), Authorize(Policy = Screen)]
    [RequestSizeLimit(2 * SalesOrderLineFile.MaxBytes + 64 * 1024)]
    public async Task<SalesOrderLineFileResult> LineFile(
        [FromQuery] SalesOrderLineFileQuery query, [FromForm(Name = SalesOrderRoutes.LineFileFormField)] IFormFile file,
        CancellationToken cancellationToken)
    {
        var text = await ReadTextAsync(file, cancellationToken);
        return await service.ReadLineFileAsync(query, text, file.Length, cancellationToken);
    }

    /// <summary>
    /// Lines of a UTF-8 barcode file, one "barcode,qty" per line (SD-UC-045, SD-BR-022), or the error rows (SD-BR-019). Nothing is
    /// saved. 404 Common-E-006 for an unknown customer; 422 SD-E-017 for a file over 1 MB or 1,000 lines.
    /// </summary>
    [HttpPost(SalesOrderRoutes.BarcodeUploads), Authorize(Policy = Screen)]
    [RequestSizeLimit(2 * SalesOrderLineFile.MaxBytes + 64 * 1024)]
    public async Task<SalesOrderLineFileResult> BarcodeUpload(
        [FromQuery] SalesOrderBarcodeUploadQuery query, [FromForm(Name = SalesOrderRoutes.LineFileFormField)] IFormFile file,
        CancellationToken cancellationToken)
    {
        var text = await ReadTextAsync(file, cancellationToken);
        return await service.ReadBarcodeFileAsync(query, text, file.Length, cancellationToken);
    }

    /// <summary>
    /// Line upload (SD-UC-044): line candidates of a UTF-8 "item code,qty" file with the customer's price and amount
    /// (SD-BR-017~021, SD-BR-401), or the error rows. Nothing is saved. 422 Common-E-005 without customerId, SD-E-017 for a file
    /// over 1 MB or 1,000 lines; 404 Common-E-006 for an unknown customer.
    /// </summary>
    [HttpPost(SalesOrderRoutes.LineUploads), Authorize(Policy = Screen)]
    [RequestSizeLimit(2 * SalesOrderLineFile.MaxBytes + 64 * 1024)]
    public async Task<SalesOrderLineUploadResult> LineUpload(
        [FromQuery] SalesOrderLineUploadQuery query, [FromForm(Name = SalesOrderRoutes.LineFileFormField)] IFormFile file,
        CancellationToken cancellationToken)
    {
        var text = await ReadTextAsync(file, cancellationToken);
        return await service.UploadLinesAsync(query, text, file.Length, cancellationToken);
    }

    /// <summary>The sales order form as PDF in the request language. 404 Common-E-006.</summary>
    [HttpGet("{id:long}/" + SalesOrderRoutes.PrintSalesOrder), Authorize(Policy = Screen)]
    public async Task<IActionResult> PrintSalesOrder(long id, CancellationToken cancellationToken) =>
        Download(await print.SalesOrderPdfAsync(id, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>The picking list as PDF. 404 Common-E-006.</summary>
    [HttpGet("{id:long}/" + SalesOrderRoutes.PrintPickingList), Authorize(Policy = Screen)]
    public async Task<IActionResult> PrintPickingList(long id, CancellationToken cancellationToken) =>
        Download(await print.PickingListPdfAsync(id, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>The set component list as PDF. 404 Common-E-006.</summary>
    [HttpGet("{id:long}/" + SalesOrderRoutes.PrintSetComponentList), Authorize(Policy = Screen)]
    public async Task<IActionResult> PrintSetComponentList(long id, CancellationToken cancellationToken) =>
        Download(await print.SetComponentListPdfAsync(id, CultureInfo.CurrentUICulture, cancellationToken));

    // The signed-in user (JWT sub); null for an API key client, which has no cart (SD-BR-601)
    private long? AppUserId() =>
        long.TryParse(User.FindFirstValue(AuthClaims.Subject), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);

    private static async Task<string> ReadTextAsync(IFormFile file, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(file.OpenReadStream(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return await reader.ReadToEndAsync(cancellationToken);
    }
}
