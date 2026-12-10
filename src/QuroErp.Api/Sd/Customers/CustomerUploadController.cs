using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.Customers;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Sd.Customers;

namespace QuroErp.Api.Sd.Customers;

/// <summary>
/// Customer files (SD-UC-048). Checking and saving a file need Full Access on the customer master screen, checked by the screen
/// path policy (SD-BR-318, BC-BR-214); the empty file is open to any signed-in user.
/// </summary>
[ApiController]
public sealed class CustomerUploadController(CustomerUploadService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.Customer;

    // Room for a file somewhat over 2 MB, so it gets SD-E-315 instead of 413; a much larger body gets 413 before it is read
    private const long RequestLimit = 2 * CustomerUploadFile.MaxBytes + 64 * 1024;

    /// <summary>The empty UTF-8 CSV file: the header line only (SD-BR-315).</summary>
    [HttpGet(CustomerRoutes.UploadTemplate), Authorize]
    public FileContentResult Template() => File(CustomerUploadService.Template(), "text/csv; charset=utf-8", "customer-upload.csv");

    /// <summary>
    /// The number of rows and the wrong rows; nothing is saved (SD-BR-316, SD-BR-317). 422 SD-E-315 when the file itself is wrong.
    /// </summary>
    [HttpPost(CustomerRoutes.UploadValidate), Authorize(Policy = Screen), RequestSizeLimit(RequestLimit)]
    public async Task<CustomerUploadCheckDto> Validate(
        [FromForm(Name = CustomerRoutes.UploadFormField)] IFormFile file, CancellationToken cancellationToken) =>
        await service.ValidateAsync(await ReadAsync(file, cancellationToken), cancellationToken);

    /// <summary>
    /// Checks the file again and saves all rows in one transaction (SD-BR-317). 400 SD-E-317 when any row is wrong (nothing is
    /// saved); 422 SD-E-315 when the file itself is wrong.
    /// </summary>
    [HttpPost(CustomerRoutes.Uploads), Authorize(Policy = Screen), RequestSizeLimit(RequestLimit)]
    public async Task<CustomerUploadResultDto> Save(
        [FromForm(Name = CustomerRoutes.UploadFormField)] IFormFile file, CancellationToken cancellationToken) =>
        await service.SaveAsync(await ReadAsync(file, cancellationToken), User.Identity!.Name!, cancellationToken);

    private static async Task<byte[]> ReadAsync(IFormFile file, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }
}
