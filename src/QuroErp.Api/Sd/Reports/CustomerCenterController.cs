using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.Reports;

/// <summary>
/// Customer center (SD-UC-046): the customers with their contacts and current AR balance as JSON, PDF or XLSX (SD-BR-812,
/// SD-BR-308). A user needs the report's menu on a role (ScreenPaths.CustomerCenterReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class CustomerCenterController(CustomerCenterService service, CustomerCenterPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.CustomerCenterReport;
    private const string Route = CustomerCenterRoutes.Base;

    /// <summary>One row per customer by customer name, at most Rows customers (SD-BR-812).</summary>
    [HttpGet(Route), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<CustomerCenterRowDto>> Get([FromQuery] CustomerCenterQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(query, cancellationToken);

    [HttpGet(Route + CustomerCenterRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] CustomerCenterQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(Route + CustomerCenterRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Xlsx([FromQuery] CustomerCenterQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
