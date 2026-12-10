using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.SalesReturns;
using QuroErp.Contracts.Sd.SalesReturns;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.SalesReturns;

/// <summary>
/// Sales returns (SD-UC-052). Reading needs the sales return screen and changes need Full Access on it, checked by the screen path
/// policy (BC-BR-214). A saved return is never changed, only voided (SD-BR-559).
/// </summary>
[ApiController, Route(SalesReturnRoutes.Base)]
public sealed class SalesReturnController(SalesReturnService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.SalesReturn;

    /// <summary>Newest first, at most 200 rows.</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesReturnSummaryDto>> Search([FromQuery] SalesReturnSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header, lines and the Credit Memo (null without one). 404 Common-E-006.</summary>
    [HttpGet("{id:long}"), Authorize(Policy = Screen)]
    public Task<SalesReturnDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>Stock item lines of the shipment with their returnable and unbilled qty (SD-BR-553, SD-BR-556).</summary>
    [HttpGet(SalesReturnRoutes.ReturnableLines), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesReturnableLineDto>> ReturnableLines([FromQuery] long shipmentId, CancellationToken cancellationToken) =>
        service.ReturnableLinesAsync(shipmentId, cancellationToken);

    /// <summary>
    /// 201 with the SR number and the Credit Memo (null when nothing was billed). 422 SD-E-551, 553, 554, MM-E-002 (closed month),
    /// MM-E-355/363 (lot), Common-E-005, BC-E-423.
    /// </summary>
    [HttpPost, Authorize(Policy = Screen)]
    public async Task<ActionResult<SalesReturnCreatedDto>> Create(SaveSalesReturnRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.SalesReturnId }, dto);
    }

    /// <summary>
    /// 200 with the void return. 409 SD-E-559 when its Credit Memo is applied, 409 Common-E-004 when updatedAt is stale, 422 SD-E-559
    /// when it is already void, MM-E-002 when the void date's month is closed, MM-E-001/009/010/356 when the stock is gone.
    /// </summary>
    [HttpPost("{id:long}/" + SalesReturnRoutes.Void), Authorize(Policy = Screen)]
    public Task<SalesReturnDto> Void(long id, VoidSalesReturnRequest request, CancellationToken cancellationToken) =>
        service.VoidAsync(id, request.UpdatedAt, User.Identity!.Name!, cancellationToken);
}
