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
/// Monthly average sales report (SD-UC-023) and its detail (SD-UC-024): the rows as JSON, PDF or XLSX (SD-BR-969). The detail is a
/// view of the same screen, so a user needs the report's menu on a role for both (ScreenPaths.MonthlyAverageSalesReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class MonthlyAverageSalesController(MonthlyAverageSalesService service, MonthlyAverageSalesPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.MonthlyAverageSalesReport;
    private const string Summary = MonthlyAverageSalesRoutes.Summary;
    private const string Detail = MonthlyAverageSalesRoutes.Detail;

    /// <summary>One row per item class (SD-BR-967).</summary>
    [HttpGet(Summary), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<MonthlyAverageSalesRowDto>> GetSummary([FromQuery] MonthlyAverageSalesQuery query, CancellationToken cancellationToken) =>
        service.SummaryAsync(query, cancellationToken);

    [HttpGet(Summary + MonthlyAverageSalesRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryPdf([FromQuery] MonthlyAverageSalesQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(Summary + MonthlyAverageSalesRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryXlsx([FromQuery] MonthlyAverageSalesQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>One row per item of one item class (SD-BR-968). 400 Common-E-005 without an item class.</summary>
    [HttpGet(Detail), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<MonthlyAverageSalesRowDto>> GetDetail([FromQuery] MonthlyAverageSalesQuery query, CancellationToken cancellationToken) =>
        service.DetailAsync(query, cancellationToken);

    [HttpGet(Detail + MonthlyAverageSalesRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailPdf([FromQuery] MonthlyAverageSalesQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(Detail + MonthlyAverageSalesRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailXlsx([FromQuery] MonthlyAverageSalesQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
