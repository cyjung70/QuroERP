using Microsoft.AspNetCore.Mvc;
using QuroErp.Application.Bc.Items;
using QuroErp.Contracts.Bc.Items;

namespace QuroErp.Api.Bc.Items;

/// <summary>/api/bc/alternate-item-groups/{id}/item-groups (BC-UC-021). Read only: any signed-in user.</summary>
[ApiController, Route(AlternateItemGroupRoutes.Base)]
public sealed class AlternateItemListController(AlternateItemListService service) : ControllerBase
{
    /// <summary>
    /// 200 with the other item groups of the alternate item group in item class and item group order, each with the plating R and G
    /// standard sales price and stock in all warehouses (SD-BR-608), and whether it opens the cart (SD-BR-602). Empty when there are none.
    /// </summary>
    [HttpGet(AlternateItemListRoutes.ItemGroups)]
    public Task<IReadOnlyList<AlternateItemListRowDto>> Get(long id, [FromQuery] string? excludeItemGroup, CancellationToken cancellationToken) =>
        service.GetAsync(id, excludeItemGroup, cancellationToken);
}
