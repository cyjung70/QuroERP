using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.Reports;

/// <summary>
/// Back order list (MM-UC-007): the orders waiting for the items of a goods receipt (MM-BR-151). Read only, for a user whose role
/// has the screen's menu (ScreenPaths.BackOrderList, BC-BR-214).
/// </summary>
[ApiController]
public sealed class BackOrderListController(BackOrderListService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.BackOrderList;

    /// <summary>One row per received Inventory item, customer and open order (MM-BR-151); 400 Common-E-005 without grNo.</summary>
    [HttpGet(BackOrderListRoutes.List), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<BackOrderRowDto>> List([FromQuery] BackOrderListQuery query, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);
}
