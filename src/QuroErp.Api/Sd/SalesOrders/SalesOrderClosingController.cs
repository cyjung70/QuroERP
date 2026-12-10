using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.SalesOrders;

/// <summary>
/// Sales order closing (SD-UC-005). Reading needs the sales order closing screen and changes need Full Access on it, checked by
/// the screen path policy (BC-BR-214).
/// </summary>
[ApiController, Route(SalesOrderClosingRoutes.Base)]
public sealed class SalesOrderClosingController(SalesOrderClosingService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.SalesOrderClosing;

    /// <summary>Every closing, latest close date first.</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesOrderClosingDto>> List(CancellationToken cancellationToken) => service.ListAsync(cancellationToken);

    /// <summary>
    /// 200 { closingId, closedCount }: sets every order dated in the period to CL and records the closing (SD-BR-013). 422
    /// Common-E-005 without closeDt, SD-E-013 for a period that does not start the day after the last closing date or ends before
    /// it starts.
    /// </summary>
    [HttpPost(SalesOrderClosingRoutes.Close), Authorize(Policy = Screen)]
    public Task<CloseSalesOrdersResult> Close(CloseSalesOrdersRequest request, CancellationToken cancellationToken) =>
        service.CloseAsync(request, User.Identity!.Name!, cancellationToken);

    /// <summary>
    /// 200 { reopenedCount }: sets the orders of the last closing back to SO or RE by their shipped qty and removes the closing
    /// (SD-BR-014). 422 Common-E-005 without closingId; 404 Common-E-006; 409 SD-E-014 when it is not the last closing.
    /// </summary>
    [HttpPost(SalesOrderClosingRoutes.Cancel), Authorize(Policy = Screen)]
    public Task<CancelSalesOrderClosingResult> Cancel(CancelSalesOrderClosingRequest request, CancellationToken cancellationToken) =>
        service.CancelAsync(request, User.Identity!.Name!, cancellationToken);
}
