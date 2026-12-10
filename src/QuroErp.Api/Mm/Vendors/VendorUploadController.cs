using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.Vendors;
using QuroErp.Contracts.Mm.Vendors;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.Vendors;

/// <summary>
/// Vendor upload (MM-UC-028). Checking and saving a file need Full Access on the vendor master screen (MM-BR-863, BC-BR-214);
/// the template is open to any signed-in user.
/// </summary>
[ApiController, Route(VendorUploadRoutes.Base)]
public sealed class VendorUploadController(VendorUploadService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.Vendor;

    // The body may carry the multipart framing on top of the largest file; the service rejects a larger file with MM-E-860
    private const long MaxRequestBytes = VendorUploadRoutes.MaxBytes + 64 * 1024;

    /// <summary>The empty CSV with the header line (MM-BR-860).</summary>
    [HttpGet(VendorUploadRoutes.Template)]
    public FileContentResult Template() => File(VendorUploadService.Template(), "text/csv; charset=utf-8", VendorUploadRoutes.Template);

    /// <summary>
    /// 200 with the row count and the error rows; nothing is saved (MM-BR-862). 400 MM-E-860 when the file cannot be read.
    /// </summary>
    [HttpPost(VendorUploadRoutes.Validate), Authorize(Policy = Screen), RequestSizeLimit(MaxRequestBytes)]
    public async Task<VendorUploadCheckDto> Validate(
        [FromForm(Name = VendorUploadRoutes.FileFormField)] IFormFile? file, CancellationToken cancellationToken)
    {
        await using var content = file?.OpenReadStream();
        return await service.ValidateAsync(content, cancellationToken);
    }

    /// <summary>
    /// 200 with the created count. 400 MM-E-862 with errors (row, column, value, reason, args) when a row has an error, and then
    /// nothing is saved (MM-BR-862); 400 MM-E-860 when the file cannot be read.
    /// </summary>
    [HttpPost, Authorize(Policy = Screen), RequestSizeLimit(MaxRequestBytes)]
    public async Task<ActionResult<VendorUploadResultDto>> Save(
        [FromForm(Name = VendorUploadRoutes.FileFormField)] IFormFile? file, CancellationToken cancellationToken)
    {
        await using var content = file?.OpenReadStream();
        var outcome = await service.SaveAsync(content, User.Identity!.Name!, cancellationToken);
        if (outcome.Rejected is not { } rejected)
        {
            return outcome.Result!;
        }
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status400BadRequest);
        problem.Extensions["code"] = rejected.Code;
        problem.Extensions["args"] = new[] { rejected.Errors.Count };
        problem.Extensions["errors"] = rejected.Errors;
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
    }
}
