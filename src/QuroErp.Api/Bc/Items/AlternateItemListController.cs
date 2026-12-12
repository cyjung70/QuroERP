using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Bc.Items;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Bc.Items;

/// <summary>
/// /api/bc/alternate-item-groups/{id}/item-groups (BC-UC-021). Read only. The list has no menu of its own and opens from a catalog
/// card, so reading needs the item catalog menu on a role: 403 Common-E-007 without it (BC-BR-214).
/// </summary>
[ApiController, Route(AlternateItemGroupRoutes.Base)]
public sealed class AlternateItemListController(AlternateItemListService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.ItemCatalog;

    /// <summary>
    /// 200 with the other item groups of the alternate item group in item class and item group order, each with the plating R and G
    /// standard sales price and stock in all warehouses (SD-BR-608), and whether it opens the cart (SD-BR-602). Empty when there are none.
    /// 404 Common-E-006 when the group does not exist in the company.
    /// </summary>
    [HttpGet(AlternateItemListRoutes.ItemGroups), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<AlternateItemListRowDto>> Get(long id, [FromQuery] string? excludeItemGroup, CancellationToken cancellationToken) =>
        service.GetAsync(id, excludeItemGroup, cancellationToken);
}
