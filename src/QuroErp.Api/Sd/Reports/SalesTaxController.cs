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
/// US Sales Tax report (SD-UC-049, SD-BR-982): the rows as JSON and the report as PDF. A user needs the report's menu on a role
/// (ScreenPaths.SalesTaxReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class SalesTaxController(SalesTaxService service, SalesTaxPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.SalesTaxReport;

    /// <summary>Per state, tax area and exemption certificate the taxable sales, exempt sales and tax (SD-BR-982).</summary>
    [HttpGet(SalesTaxRoutes.Base), Authorize(Policy = Screen)]
    public Task<SalesTaxReportDto> Get([FromQuery] SalesTaxQuery query, CancellationToken cancellationToken) =>
        service.ReportAsync(query, cancellationToken);

    [HttpGet(SalesTaxRoutes.Pdf), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] SalesTaxQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
