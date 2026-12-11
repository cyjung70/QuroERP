using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Contracts.Mm.Inventory;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.Inventory;

/// <summary>
/// Inventory month closing (MM-UC-008) and its cost adjustments. Any signed-in user can read; the calculation, a line edit and the
/// confirm need Full Access on the month closing screen, and the cancel Full Access on the closing cancel screen (MM-BR-415, BC-BR-214).
/// </summary>
[ApiController]
public sealed class InventoryClosingController(InventoryClosingService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.InventoryClosing;
    private const string CancelScreen = ScreenPolicy.Prefix + ScreenPaths.InventoryClosingCancel;

    /// <summary>The last closed month, the next target month, the DRAFT and the edit setting (MM-BR-406).</summary>
    [HttpGet(InventoryClosingRoutes.Base), Authorize]
    public Task<InventoryClosingDto> Get(CancellationToken cancellationToken) => service.GetAsync(cancellationToken);

    /// <summary>
    /// 201 with the new DRAFT (MM-BR-416). 409 Common-E-004 when yearMonth is not the target month; 422 Common-E-002, MM-E-401,
    /// MM-E-402, MM-E-407, MM-E-408.
    /// </summary>
    [HttpPost(InventoryClosingRoutes.Calculate), Authorize(Policy = Screen)]
    public async Task<ActionResult<CalculateClosingResult>> Calculate(CalculateClosingRequest request, CancellationToken cancellationToken)
    {
        var result = await service.CalculateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(GetCostAdjustment), new { id = result.CostAdjustmentId }, result);
    }

    /// <summary>
    /// 200: the month is closed (MM-BR-418). 409 Common-E-004 not the target month, MM-E-419 not a DRAFT of it, MM-E-418 changed since
    /// the calculation; 422 Common-E-002, MM-E-401, MM-E-402, MM-E-407, MM-E-408.
    /// </summary>
    [HttpPost(InventoryClosingRoutes.Close), Authorize(Policy = Screen)]
    public Task<CloseInventoryResult> Close(CloseInventoryRequest request, CancellationToken cancellationToken) =>
        service.CloseAsync(request, User.Identity!.Name!, cancellationToken);

    /// <summary>200: the last closed month is open again (MM-BR-403). 409 Common-E-004 no closed month or not the last one; 422 Common-E-002.</summary>
    [HttpPost(InventoryClosingRoutes.Cancel), Authorize(Policy = CancelScreen)]
    public Task<CancelClosingResult> Cancel(CancelClosingRequest request, CancellationToken cancellationToken) =>
        service.CancelAsync(request, User.Identity!.Name!, cancellationToken);

    /// <summary>Newest first. 422 Common-E-002 for a bad month or status.</summary>
    [HttpGet(InventoryClosingRoutes.CostAdjustments), Authorize]
    public Task<IReadOnlyList<CostAdjustmentSummaryDto>> SearchCostAdjustments(
        [FromQuery] CostAdjustmentSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header and lines (MM-BR-417). 404 Common-E-006.</summary>
    [HttpGet(InventoryClosingRoutes.CostAdjustmentById), Authorize]
    public Task<CostAdjustmentDto> GetCostAdjustment(long id, CancellationToken cancellationToken) =>
        service.GetCostAdjustmentAsync(id, cancellationToken);

    /// <summary>
    /// 200 with the line (MM-BR-420, MM-BR-421). 404 Common-E-006; 409 MM-E-419 not a DRAFT, Common-E-004 stale; 422 MM-E-420, MM-E-421,
    /// MM-E-422, Common-E-002.
    /// </summary>
    [HttpPut(InventoryClosingRoutes.CostAdjustmentLine), Authorize(Policy = Screen)]
    public Task<CostAdjustmentLineDto> UpdateLine(
        long id, long lineId, UpdateCostAdjustmentLineRequest request, CancellationToken cancellationToken) =>
        service.UpdateLineAsync(id, lineId, request, User.Identity!.Name!, cancellationToken);
}
