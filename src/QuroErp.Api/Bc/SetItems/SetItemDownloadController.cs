using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Bc.SetItems;
using QuroErp.Contracts.Bc.SetItems;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Bc.SetItems;

/// <summary>
/// Set item download (BC-UC-018, SD-BR-510), for the users the set item download menu is assigned to: 403 Common-E-007 without it
/// (BC-BR-214).
/// </summary>
[ApiController, Route(SetItemRoutes.Base), Authorize(Policy = ScreenPolicy.Prefix + ScreenPaths.SetItemDownload)]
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
