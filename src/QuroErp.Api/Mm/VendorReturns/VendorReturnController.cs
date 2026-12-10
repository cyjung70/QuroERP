using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.VendorReturns;
using QuroErp.Contracts.Mm.VendorReturns;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.VendorReturns;

/// <summary>
/// Vendor returns (MM-UC-033). Reading needs the vendor return screen and changes need Full Access on it, checked by the screen
/// path policy (BC-BR-214). A saved return is never changed, only voided (MM-BR-789).
/// </summary>
[ApiController, Route(VendorReturnRoutes.Base)]
public sealed class VendorReturnController(VendorReturnService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.VendorReturn;

    /// <summary>Newest first, at most 200 rows.</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<VendorReturnSummaryDto>> Search([FromQuery] VendorReturnSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header, lines and the Debit Memo (null without one). 404 Common-E-006.</summary>
    [HttpGet("{id:long}"), Authorize(Policy = Screen)]
    public Task<VendorReturnDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>Inventory item lines of the receipt with their returnable and uninvoiced qty (MM-BR-783, MM-BR-786).</summary>
    [HttpGet(VendorReturnRoutes.ReturnableLines), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<ReturnableLineDto>> ReturnableLines([FromQuery] long goodsReceiptId, CancellationToken cancellationToken) =>
        service.ReturnableLinesAsync(goodsReceiptId, cancellationToken);

    /// <summary>
    /// 201 with the VR number and the Debit Memo (null when nothing was invoiced). 422 MM-E-781, 783, 784, MM-E-001/009/010
    /// (negative stock), MM-E-355/356 (lot), MM-E-002 (closed month), Common-E-005, BC-E-423.
    /// </summary>
    [HttpPost, Authorize(Policy = Screen)]
    public async Task<ActionResult<VendorReturnCreatedDto>> Create(SaveVendorReturnRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.VendorReturnId }, dto);
    }

    /// <summary>
    /// 200 with the void return. 409 MM-E-789 when a payment cleared its Debit Memo, 409 Common-E-004 when updatedAt is stale,
    /// 422 MM-E-789 when it is already void, MM-E-002 when the void date's month is closed.
    /// </summary>
    [HttpPost("{id:long}/" + VendorReturnRoutes.Void), Authorize(Policy = Screen)]
    public Task<VendorReturnDto> Void(long id, VoidVendorReturnRequest request, CancellationToken cancellationToken) =>
        service.VoidAsync(id, request.UpdatedAt, User.Identity!.Name!, cancellationToken);
}
