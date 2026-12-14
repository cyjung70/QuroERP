using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Bc.Items;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Bc.Items;

/// <summary>
/// Item upload (BC-UC-025). Checking and saving need Full Access on the item master screen, checked by its screen path policy
/// (MM-BR-829, BC-BR-214).
/// </summary>
[ApiController, Route(ItemUploadRoutes.Base)]
public sealed class ItemUploadController(ItemUploadService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.Item;

    // Room for the multipart envelope around a file at the limit; a larger file is refused by the service with MM-E-826
    private const long RequestLimit = 2L * ItemUploadRoutes.MaxBytes + 64 * 1024;

    /// <summary>The heading-only UTF-8 CSV file (MM-BR-826).</summary>
    [HttpGet(ItemUploadRoutes.Template)]
    public FileContentResult Template() => File(ItemUploadService.Template(), "text/csv; charset=utf-8", ItemUploadRoutes.Template);

    /// <summary>
    /// 200 with the row count and the error rows; nothing is saved (MM-BR-828). multipart/form-data field "file".
    /// 400 MM-E-826 for a file error (MM-BR-826).
    /// </summary>
    [HttpPost(ItemUploadRoutes.Validate), Authorize(Policy = Screen)]
    [RequestSizeLimit(RequestLimit)]
    public async Task<ItemUploadCheckDto> Validate(
        [FromForm(Name = ItemUploadRoutes.FormField)] IFormFile? file, CancellationToken cancellationToken)
    {
        await using var content = file?.OpenReadStream();
        return await service.ValidateAsync(content, file?.Length ?? 0, cancellationToken);
    }

    /// <summary>
    /// 200 with the number of items registered in one transaction (MM-BR-828). 400 MM-E-826 for a file error; 400 MM-E-828 with
    /// "errors" when any row is wrong, and nothing is saved.
    /// </summary>
    [HttpPost, Authorize(Policy = Screen)]
    [RequestSizeLimit(RequestLimit)]
    public async Task<ItemUploadResultDto> Save(
        [FromForm(Name = ItemUploadRoutes.FormField)] IFormFile? file, CancellationToken cancellationToken)
    {
        await using var content = file?.OpenReadStream();
        return await service.SaveAsync(content, file?.Length ?? 0, User.Identity!.Name!, cancellationToken);
    }
}
