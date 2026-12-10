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
/// Open balance report (SD-UC-041): one customer's invoices and Credit Memos with a current balance as JSON or PDF. A user needs the
/// report's menu on a role (ScreenPaths.OpenBalanceReport, BC-BR-214). 400 Common-E-005 without a customer, 404 Common-E-006 when the
/// company has no such customer.
/// </summary>
[ApiController]
public sealed class OpenBalanceController(OpenBalanceService service, OpenBalancePrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.OpenBalanceReport;

    /// <summary>The documents by currency and document date with a total per currency and in the base currency (SD-BR-809, SD-BR-821).</summary>
    [HttpGet(OpenBalanceRoutes.Report), Authorize(Policy = Screen)]
    public Task<OpenBalanceReportDto> Get([FromQuery] OpenBalanceQuery query, CancellationToken cancellationToken) =>
        service.ReportAsync(query, cancellationToken);

    [HttpGet(OpenBalanceRoutes.Report + OpenBalanceRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] OpenBalanceQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
