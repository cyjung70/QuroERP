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
/// Lost sales order report (SD-UC-008) and its detail (SD-UC-009): the rows as JSON, PDF or XLSX (SD-BR-969). The detail is a view
/// of the same screen, so a user needs the report's menu on a role for both (ScreenPaths.LostSalesOrderReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class LostSalesOrderController(LostSalesOrderService service, LostSalesOrderPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.LostSalesOrderReport;
    private const string Summary = LostSalesOrderRoutes.Summary;
    private const string Detail = LostSalesOrderRoutes.Detail;

    /// <summary>One row per item class (SD-BR-962).</summary>
    [HttpGet(Summary), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<LostSalesOrderRowDto>> GetSummary([FromQuery] LostSalesOrderQuery query, CancellationToken cancellationToken) =>
        service.SummaryAsync(query, cancellationToken);

    [HttpGet(Summary + LostSalesOrderRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryPdf([FromQuery] LostSalesOrderQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(Summary + LostSalesOrderRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryXlsx([FromQuery] LostSalesOrderQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>One row per lost order line (SD-BR-963).</summary>
    [HttpGet(Detail), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<LostSalesOrderDetailRowDto>> GetDetail([FromQuery] LostSalesOrderQuery query, CancellationToken cancellationToken) =>
        service.DetailAsync(query, cancellationToken);

    [HttpGet(Detail + LostSalesOrderRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailPdf([FromQuery] LostSalesOrderQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(Detail + LostSalesOrderRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailXlsx([FromQuery] LostSalesOrderQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
