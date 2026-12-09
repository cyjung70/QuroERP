using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.Catalog;
using QuroErp.Contracts.Sd.Catalog;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.Catalog;

/// <summary>
/// Item catalog (SD-UC-028). Reading needs the item catalog menu on a role, checked by the screen path policy (BC-BR-214). The
/// card image is the item image API with the item group code (GET api/bc/items/{itemGroupCd}/image, SD-BR-607).
/// </summary>
[ApiController, Route(ItemCatalogRoutes.Base)]
public sealed class ItemCatalogController(ItemCatalogService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.ItemCatalog;

    /// <summary>200 with one page of item group cards, 18 per page, and the page list (SD-BR-606).</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<ItemCatalogPageDto> Get([FromQuery] ItemCatalogQuery query, CancellationToken cancellationToken) =>
        service.GetPageAsync(query, cancellationToken);
}
