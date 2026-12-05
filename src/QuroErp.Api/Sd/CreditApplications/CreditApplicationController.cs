using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.CreditApplications;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.CreditApplications;

/// <summary>
/// Credit Memo applications to a sales invoice (SD-UC-030). Reading needs the apply screen and saving needs Full Access on it,
/// checked by the screen path policy (BC-BR-214). A save answers 409 Common-E-004 when the invoice's updatedAt is stale.
/// </summary>
[ApiController, Route(CreditApplicationRoutes.Base)]
public sealed class CreditApplicationController(CreditApplicationService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.CreditMemoApply;

    /// <summary>
    /// The invoice's total, paid, applied and balance, the customer's Credit Memos with credit left and this path's lines
    /// (SD-BR-259). 404 Common-E-006; 422 Common-E-005 for an applyFlag other than I or C.
    /// </summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<CreditApplicationDto> Get(long id, [FromQuery] string? applyFlag, CancellationToken cancellationToken) =>
        service.GetAsync(id, applyFlag, cancellationToken);

    /// <summary>
    /// 200 with the application after the save; both documents' balances change (SD-BR-253). 422 SD-E-251, 252, 254, 255, 262,
    /// Common-E-005, Common-E-006, BC-E-412; 404 Common-E-006 for the invoice.
    /// </summary>
    [HttpPut, Authorize(Policy = Screen)]
    public Task<CreditApplicationDto> Save(
        long id, [FromQuery] string? applyFlag, SaveCreditApplicationRequest request, CancellationToken cancellationToken) =>
        service.SaveAsync(id, applyFlag, request, User.Identity!.Name!, cancellationToken);
}
