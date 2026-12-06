using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Bc.CustomerNames;
using QuroErp.Contracts.Bc.CustomerNames;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Bc.CustomerNames;

/// <summary>
/// The customer name change (BC-UC-016). Any signed-in user can preview, as customers are readable by every signed-in user. The
/// change needs the customer change permission, Full Access on the customer screen: the same server check as SD-BR-306 (SD-BR-313).
/// </summary>
[ApiController, Route(CustomerNameChangeRoutes.Base)]
public sealed class CustomerNameChangeController(CustomerNameChangeService service) : ControllerBase
{
    private const string CustomerScreen = ScreenPolicy.Prefix + ScreenPaths.Customer;

    /// <summary>The mode, the normalized name, the target customer and the document counts; nothing changes. 422 SD-E-310, SD-E-314.</summary>
    [HttpGet(CustomerNameChangeRoutes.Preview)]
    public Task<CustomerNameChangePreviewDto> Preview(
        [FromQuery] long customerId, [FromQuery] string? newName, CancellationToken cancellationToken) =>
        service.PreviewAsync(customerId, newName, cancellationToken);

    /// <summary>200 with the mode and the renamed or moved document counts. 422 SD-E-310, SD-E-314; 403 without the permission.</summary>
    [HttpPost, Authorize(Policy = CustomerScreen)]
    public Task<CustomerNameChangeResultDto> Change(ChangeCustomerNameRequest request, CancellationToken cancellationToken) =>
        service.ChangeAsync(request, User.Identity!.Name!, cancellationToken);
}
