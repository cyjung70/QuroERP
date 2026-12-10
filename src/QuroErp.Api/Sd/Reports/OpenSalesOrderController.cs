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
/// Open sales order report (SD-UC-006) and its detail (SD-UC-007): the rows as JSON, PDF or XLSX (SD-BR-969). The detail is a view
/// of the same screen, so a user needs the report's menu on a role for both (ScreenPaths.OpenSalesOrderReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class OpenSalesOrderController(OpenSalesOrderService service, OpenSalesOrderPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.OpenSalesOrderReport;
    private const string Summary = OpenSalesOrderRoutes.Summary;
    private const string Detail = OpenSalesOrderRoutes.Detail;

    /// <summary>One row per customer (SD-BR-960).</summary>
    [HttpGet(Summary), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<OpenSalesOrderRowDto>> GetSummary([FromQuery] OpenSalesOrderQuery query, CancellationToken cancellationToken) =>
        service.SummaryAsync(query, cancellationToken);

    [HttpGet(Summary + OpenSalesOrderRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryPdf([FromQuery] OpenSalesOrderQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(Summary + OpenSalesOrderRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryXlsx([FromQuery] OpenSalesOrderQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>One row per order line still to ship, of one customer or every customer of the conditions (SD-BR-961).</summary>
    [HttpGet(Detail), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<OpenSalesOrderDetailRowDto>> GetDetail([FromQuery] OpenSalesOrderQuery query, CancellationToken cancellationToken) =>
        service.DetailAsync(query, cancellationToken);

    [HttpGet(Detail + OpenSalesOrderRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailPdf([FromQuery] OpenSalesOrderQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(Detail + OpenSalesOrderRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailXlsx([FromQuery] OpenSalesOrderQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
