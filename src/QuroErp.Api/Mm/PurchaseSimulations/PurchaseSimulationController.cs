using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.PurchaseSimulations;
using QuroErp.Contracts.Mm.PurchaseOrders;
using QuroErp.Contracts.Mm.PurchaseSimulations;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.PurchaseSimulations;

/// <summary>
/// Purchase simulation (MM-UC-002). Reading needs the purchase simulation screen and changes need Full Access on it, checked by
/// the screen path policy (BC-BR-214). Writes to a saved simulation answer 409 Common-E-004 when updatedAt is stale (MM-BR-512).
/// </summary>
[ApiController, Route(PurchaseSimulationRoutes.Base)]
public sealed class PurchaseSimulationController(PurchaseSimulationService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.PurchaseSimulation;

    /// <summary>The source list with the recommended order quantities for today (MM-BR-501~506).</summary>
    [HttpGet(PurchaseSimulationRoutes.Sources), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<PurchaseSimulationSourceDto>> Sources([FromQuery] PurchaseSimulationSourceQuery query, CancellationToken cancellationToken) =>
        service.SourcesAsync(query, cancellationToken);

    /// <summary>The source rows with a recommended quantity above 0 as XLSX in the request language (MM-BR-509).</summary>
    [HttpGet(PurchaseSimulationRoutes.SourcesXlsx), Authorize(Policy = Screen)]
    public async Task<IActionResult> SourcesXlsx([FromQuery] PurchaseSimulationSourceQuery query, CancellationToken cancellationToken)
    {
        var file = await service.ExportAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// 201 with the new draft purchase order's id and number (MM-BR-508, MM-BR-513). 422 Common-E-005 without vendor or lines,
    /// MM-E-507 for a quantity of 0 or less, Common-E-006 for an unknown vendor, and the purchase order checks (MM-E-011~031).
    /// </summary>
    [HttpPost(PurchaseSimulationRoutes.PurchaseOrders), Authorize(Policy = Screen)]
    public async Task<ActionResult<SimulationPurchaseOrderDto>> CreatePurchaseOrder(
        CreateSimulationPurchaseOrderRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreatePurchaseOrderAsync(request, User.Identity!.Name!, cancellationToken);
        return Created($"/{PurchaseOrderRoutes.Base}/{dto.Id}", dto);
    }

    /// <summary>Saved simulations, newest first, at most 200 rows (MM-BR-511).</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<PurchaseSimulationSummaryDto>> Search([FromQuery] PurchaseSimulationSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>A saved simulation with its stored values (MM-BR-511). 404 Common-E-006.</summary>
    [HttpGet("{id:long}"), Authorize(Policy = Screen)]
    public Task<PurchaseSimulationDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>201 with the saved simulation and its PS number (MM-BR-510). 422 Common-E-005 without lines, MM-E-507, Common-E-006.</summary>
    [HttpPost, Authorize(Policy = Screen)]
    public async Task<ActionResult<PurchaseSimulationDto>> Create(SavePurchaseSimulationRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>200 with the changed simulation (MM-BR-512). 422 MM-E-507, Common-E-006; 409 Common-E-004.</summary>
    [HttpPut("{id:long}"), Authorize(Policy = Screen)]
    public Task<PurchaseSimulationDto> Update(long id, UpdatePurchaseSimulationRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>204 (MM-BR-512). 409 Common-E-004.</summary>
    [HttpDelete("{id:long}"), Authorize(Policy = Screen)]
    public async Task<IActionResult> Delete(long id, [FromQuery] DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, updatedAt, cancellationToken);
        return NoContent();
    }
}
