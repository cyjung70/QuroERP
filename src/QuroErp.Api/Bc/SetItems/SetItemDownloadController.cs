using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Application.Bc.SetItems;
using QuroErp.Contracts.Bc.SetItems;

namespace QuroErp.Api.Bc.SetItems;

/// <summary>
/// Set item download (BC-UC-018, SD-BR-510): read only, so any signed-in user or API client can call it (FallbackPolicy), like the
/// set item composition read.
/// </summary>
[ApiController, Route(SetItemRoutes.Base)]
public sealed class SetItemDownloadController(SetItemDownloadService service) : ControllerBase
{
    /// <summary>A page of the components of the Kits and Sets whose code starts with itemCd, in set, sequence order.</summary>
    [HttpGet(SetItemRoutes.Components)]
    public Task<SetComponentListDto> Search([FromQuery] SetComponentSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Every row of the same conditions as one XLSX sheet; page and size are ignored.</summary>
    [HttpGet(SetItemRoutes.ComponentsXlsx)]
    public async Task<IActionResult> Xlsx([FromQuery] SetComponentSearchQuery query, CancellationToken cancellationToken)
    {
        var file = await service.ExcelAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
