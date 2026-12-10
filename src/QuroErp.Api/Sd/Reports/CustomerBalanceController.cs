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
/// Customer balance report (SD-UC-035) and its detail (SD-UC-036): the rows as JSON or PDF. The detail is a view of the same screen,
/// so a user needs the report's menu on a role for both (ScreenPaths.CustomerBalanceReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class CustomerBalanceController(CustomerBalanceService service, CustomerBalancePrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.CustomerBalanceReport;
    private const string Summary = CustomerBalanceRoutes.Summary;
    private const string Detail = CustomerBalanceRoutes.Detail;

    /// <summary>One row per document currency and customer with an as-of balance not 0 (SD-BR-805, SD-BR-821).</summary>
    [HttpGet(Summary), Authorize(Policy = Screen)]
    public Task<CustomerBalanceReportDto<CustomerBalanceRowDto>> GetSummary(
        [FromQuery] CustomerBalanceQuery query, CancellationToken cancellationToken) =>
        service.SummaryAsync(query, cancellationToken);

    [HttpGet(Summary + CustomerBalanceRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryPdf([FromQuery] CustomerBalanceQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>One row per document with an as-of balance of the picked customers, with each customer's running balance (SD-BR-805).</summary>
    [HttpGet(Detail), Authorize(Policy = Screen)]
    public Task<CustomerBalanceReportDto<CustomerBalanceDetailRowDto>> GetDetail(
        [FromQuery] CustomerBalanceQuery query, CancellationToken cancellationToken) =>
        service.DetailAsync(query, cancellationToken);

    [HttpGet(Detail + CustomerBalanceRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailPdf([FromQuery] CustomerBalanceQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
