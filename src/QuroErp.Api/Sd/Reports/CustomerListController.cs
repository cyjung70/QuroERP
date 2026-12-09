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
/// Customer list (SD-UC-047): the customers with their contacts, address and current AR balance as JSON, PDF or XLSX (SD-BR-813,
/// SD-BR-308). A user needs the report's menu on a role (ScreenPaths.CustomerListReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class CustomerListController(CustomerListService service, CustomerListPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.CustomerListReport;
    private const string Route = CustomerListRoutes.Base;

    /// <summary>One row per customer by customer name, at most Rows customers (SD-BR-813).</summary>
    [HttpGet(Route), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<CustomerListRowDto>> Get([FromQuery] CustomerListQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(query, cancellationToken);

    [HttpGet(Route + CustomerListRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] CustomerListQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(Route + CustomerListRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Xlsx([FromQuery] CustomerListQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
