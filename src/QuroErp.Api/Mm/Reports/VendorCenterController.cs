using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.Reports;

/// <summary>
/// Vendor center (MM-UC-026): the vendors with their current amount due as JSON or PDF. A user needs the report's menu on a role
/// (ScreenPaths.VendorCenterReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class VendorCenterController(VendorCenterService service, VendorCenterPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.VendorCenterReport;

    /// <summary>One row per vendor and document currency, by vendor name (MM-BR-977).</summary>
    [HttpGet(VendorCenterRoutes.Base), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<VendorCenterRowDto>> Get([FromQuery] VendorCenterQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(query, cancellationToken);

    [HttpGet(VendorCenterRoutes.Base + VendorCenterRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] VendorCenterQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
