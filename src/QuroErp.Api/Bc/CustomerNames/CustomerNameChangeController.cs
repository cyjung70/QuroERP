using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Bc.CustomerNames;
using QuroErp.Contracts.Bc.CustomerNames;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Bc.CustomerNames;

/// <summary>
/// The customer name change (BC-UC-016), checked by its own screen path policy (SD-BR-313, BC-BR-214): the preview needs the menu
/// assigned to the caller's role, the change needs Full Access on it. The customer master menu is not checked.
/// </summary>
[ApiController, Route(CustomerNameChangeRoutes.Base), Authorize(Policy = Screen)]
public sealed class CustomerNameChangeController(CustomerNameChangeService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.ChangeCustomerName;

    /// <summary>The mode, the normalized name, the target customer and the document counts; nothing changes. 422 SD-E-310, SD-E-314.</summary>
    [HttpGet(CustomerNameChangeRoutes.Preview)]
    public Task<CustomerNameChangePreviewDto> Preview(
        [FromQuery] long customerId, [FromQuery] string? newName, CancellationToken cancellationToken) =>
        service.PreviewAsync(customerId, newName, cancellationToken);

    /// <summary>
    /// 200 with the mode and the renamed or moved document counts. 422 SD-E-310, SD-E-314; 409 Common-E-004 when the mode or the
    /// target customer is not the confirmed one; 403 Common-E-007 without Full Access.
    /// </summary>
    [HttpPost]
    public Task<CustomerNameChangeResultDto> Change(ChangeCustomerNameRequest request, CancellationToken cancellationToken) =>
        service.ChangeAsync(request, User.Identity!.Name!, cancellationToken);
}
