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
/// AR aging report (SD-UC-032) and its detail (SD-UC-033): the rows as JSON or PDF. The detail is a view of the same screen, so a
/// user needs the report's menu on a role for both (ScreenPaths.ArAgingReport, BC-BR-214). 400 SD-E-802 when the bucket days are
/// not 1 to 365.
/// </summary>
[ApiController]
public sealed class ArAgingController(ArAgingService service, ArAgingPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.ArAgingReport;
    private const string Summary = ArAgingRoutes.Summary;
    private const string Detail = ArAgingRoutes.Detail;

    /// <summary>One row per document currency and customer (SD-BR-803, SD-BR-821).</summary>
    [HttpGet(Summary), Authorize(Policy = Screen)]
    public Task<ArAgingReportDto<ArAgingRowDto>> GetSummary([FromQuery] ArAgingQuery query, CancellationToken cancellationToken) =>
        service.SummaryAsync(query, cancellationToken);

    [HttpGet(Summary + ArAgingRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryPdf([FromQuery] ArAgingQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>One row per document with a balance, of one customer or every customer (SD-BR-803).</summary>
    [HttpGet(Detail), Authorize(Policy = Screen)]
    public Task<ArAgingReportDto<ArAgingDetailRowDto>> GetDetail([FromQuery] ArAgingQuery query, CancellationToken cancellationToken) =>
        service.DetailAsync(query, cancellationToken);

    [HttpGet(Detail + ArAgingRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailPdf([FromQuery] ArAgingQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
