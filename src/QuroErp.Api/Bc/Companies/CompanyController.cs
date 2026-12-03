using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Common.Auth;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Bc.Companies;

/// <summary>
/// The company (BC-UC-007, docs/architecture/print-documents.md). Any signed-in user can read it and its logo. Changes need Full Access on the company screen
/// (BC-BR-305), checked by the screen path policy. The company list and a new company (TASK-CORE-101) need the same. There is no
/// DELETE of a company and no change of its code (BC-BR-301, 405).
/// </summary>
[ApiController]
public sealed class CompanyController(
    CompanyService companies, CompanyLogoService logos, CompanyBasicDataService basicData, ICompanyContext companyContext) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.Company;

    [HttpGet(CompanyRoutes.Base)]
    public Task<CompanyDto> Get(CancellationToken cancellationToken) => companies.GetAsync(cancellationToken);

    /// <summary>
    /// 200 with the saved company. 400 BC-E-313 or an unknown property (BC-BR-307), 422 BC-E-302~316, 409 Common-E-004 or
    /// BC-E-312/313/316 when trading data blocks the change.
    /// </summary>
    [HttpPut(CompanyRoutes.Base), Authorize(Policy = Screen)]
    public Task<CompanyDto> Update(UpdateCompanyRequest request, CancellationToken cancellationToken) =>
        companies.UpdateAsync(request, User.Identity!.Name!, cancellationToken);

    [HttpGet(CompanyRoutes.List), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<CompanySummaryDto>> List(CancellationToken cancellationToken) => basicData.ListAsync(cancellationToken);

    /// <summary>
    /// 201 with the new id and the first admin's temporary password (BC-BR-301). 422 BC-E-301/302/312/313/314/318 or BC-E-122,
    /// 409 BC-E-301 when the code is used, 400 for an unknown property.
    /// </summary>
    [HttpPost(CompanyRoutes.List), Authorize(Policy = Screen)]
    public async Task<IActionResult> Create(CreateCompanyRequest request, CancellationToken cancellationToken)
    {
        var created = await basicData.CreateAsync(
            new NewCompany(request.CompanyCode, request.Name, request.CountryCode, request.TimeZone, request.AdminUserId,
                request.BaseCurrencyCode, request.DefaultLangCode),
            User.Identity!.Name!, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, new CompanyCreatedDto(created.CompanyId, created.TemporaryPassword));
    }

    /// <summary>
    /// 204. Only a system admin (403 BC-E-322). 404 for an unknown code, 400 BC-E-323 for the signed-in company or the last active
    /// company with a system admin (BC-BR-322, BC-BR-323).
    /// </summary>
    [HttpPost(CompanyRoutes.Deactivate), Authorize(Policy = Screen)]
    public async Task<IActionResult> Deactivate(string companyCode, CancellationToken cancellationToken)
    {
        await basicData.SetActiveAsync(companyCode, false, User.GetAppUserId(), companyContext.CompanyId, User.Identity!.Name!, cancellationToken);
        return NoContent();
    }

    /// <summary>204. Only a system admin (403 BC-E-322). 404 for an unknown code (BC-BR-322, BC-BR-323).</summary>
    [HttpPost(CompanyRoutes.Activate), Authorize(Policy = Screen)]
    public async Task<IActionResult> Activate(string companyCode, CancellationToken cancellationToken)
    {
        await basicData.SetActiveAsync(companyCode, true, User.GetAppUserId(), companyContext.CompanyId, User.Identity!.Name!, cancellationToken);
        return NoContent();
    }

    [HttpGet(CompanyRoutes.Logo)]
    public async Task<IActionResult> GetLogo(CancellationToken cancellationToken)
    {
        var logo = await logos.GetLogoAsync(cancellationToken);
        return File(logo.Content, logo.ContentType);
    }

    /// <summary>multipart/form-data with field "file". PNG or JPEG up to 1 MB.</summary>
    [HttpPut(CompanyRoutes.Logo), Authorize(Policy = Screen)]
    [RequestSizeLimit(CompanyRoutes.LogoMaxBytes + 64 * 1024)]
    public async Task<IActionResult> UploadLogo([FromForm(Name = CompanyRoutes.LogoFormField)] IFormFile file, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        await logos.UploadLogoAsync(buffer.ToArray(), User.Identity!.Name!, cancellationToken);
        return NoContent();
    }

    [HttpDelete(CompanyRoutes.Logo), Authorize(Policy = Screen)]
    public async Task<IActionResult> DeleteLogo(CancellationToken cancellationToken)
    {
        await logos.DeleteLogoAsync(User.Identity!.Name!, cancellationToken);
        return NoContent();
    }
}
