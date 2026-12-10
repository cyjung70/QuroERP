using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.Reports;

/// <summary>
/// Daily report (SD-UC-042): the day's invoices, Credit Memos, goods receipts, payments and receipts as JSON, or the day's sales per
/// customer and receipts as PDF (SD-BR-810). A user needs the report's menu on a role (ScreenPaths.DailyReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class DailyReportController(DailyReportService service, DailyReportPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.DailyReport;

    /// <summary>The day's documents by type and number; the date is today in the company time zone without curDt.</summary>
    [HttpGet(DailyReportRoutes.Report), Authorize(Policy = Screen)]
    public Task<DailyReportDto> Get([FromQuery] DailyReportQuery query, CancellationToken cancellationToken) =>
        service.ReportAsync(query, cancellationToken);

    [HttpGet(DailyReportRoutes.Report + DailyReportRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] DailyReportQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
