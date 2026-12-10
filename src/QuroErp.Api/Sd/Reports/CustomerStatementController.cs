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
/// Customer statement report (SD-UC-038) and its statements (SD-UC-039): the rows as JSON or PDF. The statements are a view of the
/// same screen, so a user needs the report's menu on a role for both (ScreenPaths.CustomerStatementReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class CustomerStatementController(CustomerStatementService service, CustomerStatementPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.CustomerStatementReport;
    private const string Summary = CustomerStatementRoutes.Summary;
    private const string Detail = CustomerStatementRoutes.Detail;

    /// <summary>One row per document currency and customer with a balance on ToDt, at most Rows customers (SD-BR-807, SD-BR-821).</summary>
    [HttpGet(Summary), Authorize(Policy = Screen)]
    public Task<CustomerStatementReportDto> GetSummary([FromQuery] CustomerStatementQuery query, CancellationToken cancellationToken) =>
        service.SummaryAsync(query, cancellationToken);

    [HttpGet(Summary + CustomerStatementRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryPdf([FromQuery] CustomerStatementQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>The statement of each picked customer and currency for the period (SD-BR-807).</summary>
    [HttpGet(Detail), Authorize(Policy = Screen)]
    public Task<CustomerStatementDetailDto> GetDetail([FromQuery] CustomerStatementQuery query, CancellationToken cancellationToken) =>
        service.DetailAsync(query, cancellationToken);

    /// <summary>The statements as PDF, one customer and currency per page.</summary>
    [HttpGet(Detail + CustomerStatementRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailPdf([FromQuery] CustomerStatementQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
