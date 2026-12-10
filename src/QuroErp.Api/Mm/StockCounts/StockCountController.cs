using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.StockCounts;
using QuroErp.Contracts.Mm.StockCounts;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.StockCounts;

/// <summary>
/// Stock counts (MM-UC-006). Any signed-in user can read; changes need Full Access on the stock count screen, checked by the screen
/// path policy (BC-BR-214).
/// </summary>
[ApiController]
public sealed class StockCountController(StockCountService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.StockCount;

    /// <summary>Newest first, at most 1000 rows.</summary>
    [HttpGet(StockCountRoutes.Base), Authorize]
    public Task<IReadOnlyList<StockCountSummaryDto>> Search([FromQuery] StockCountSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>
    /// The count sheet: the book qty of every countable item in the warehouse at the count date per Location and Lot (MM-BR-301).
    /// 422 Common-E-005 without a warehouse, Common-E-002 for a warehouse not in use or an unknown code, MM-E-710 the consignment
    /// warehouse.
    /// </summary>
    [HttpGet(StockCountRoutes.Sheet), Authorize]
    public Task<StockCountSheetDto> Sheet([FromQuery] StockCountSheetQuery query, CancellationToken cancellationToken) =>
        service.GetSheetAsync(query, cancellationToken);

    /// <summary>Header and lines. 404 Common-E-006.</summary>
    [HttpGet(StockCountRoutes.ById), Authorize]
    public Task<StockCountDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>
    /// 201: saves the count and posts each difference as a CT movement on the count date (MM-BR-302~308, MM-BR-358). 422
    /// Common-E-005/002, MM-E-305, 306, 358, 710, 713, 363, 355, MM-E-002 a closed month, and the inventory checks (MM-E-001, 009,
    /// 010, 356, 714, 916).
    /// </summary>
    [HttpPost(StockCountRoutes.Base), Authorize(Policy = Screen)]
    public async Task<ActionResult<StockCountDto>> Create(SaveStockCountRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.Header.Id }, dto);
    }

    /// <summary>Changes the remarks only (MM-BR-307). 404 Common-E-006; 409 Common-E-004 when stale; 422 MM-E-307 for any other change.</summary>
    [HttpPut(StockCountRoutes.ById), Authorize(Policy = Screen)]
    public Task<StockCountDto> Update(long id, SaveStockCountRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, User.Identity!.Name!, cancellationToken);

    /// <summary>204: reverses every difference movement and deletes the count (MM-BR-307). 404 Common-E-006; 409 Common-E-004; 422 MM-E-002, the inventory checks.</summary>
    [HttpDelete(StockCountRoutes.ById), Authorize(Policy = Screen)]
    public async Task<IActionResult> Delete(long id, [FromQuery] DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, updatedAt, User.Identity!.Name!, cancellationToken);
        return NoContent();
    }
}
