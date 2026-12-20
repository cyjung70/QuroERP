using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.OnHand;
using QuroErp.Contracts.Mm.OnHand;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.OnHand;

/// <summary>
/// On-hand search by item, warehouse, Location and Lot (TASK-CORE-142): the MCP tool stock_on_hand and other clients read it
/// (mcp-server.md 3장). A user needs the inventory statement menu on a role (ScreenPaths.InventoryStatementReport, BC-BR-214).
/// </summary>
[ApiController, Route(OnHandRoutes.Base)]
public sealed class OnHandController(OnHandService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.InventoryStatementReport;

    /// <summary>
    /// The signed-in company's mm_onhand keys (item, warehouse, Location, Lot) whose on hand is not zero, of the item and the
    /// warehouse when given: page Page (default 1) of Size rows (default 50, at most 500) and the row count.
    /// </summary>
    /// <response code="403">Common-E-007 without the inventory statement screen.</response>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<OnHandListDto> Search([FromQuery] OnHandQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);
}
