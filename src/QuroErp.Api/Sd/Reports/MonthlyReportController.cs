using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.Reports;

/// <summary>
/// Monthly report (SD-UC-043): this year, the month before last, last month and this month of an as-of date as JSON or PDF
/// (SD-BR-811). A user needs the report's menu on a role (ScreenPaths.MonthlyReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class MonthlyReportController(MonthlyReportService service, MonthlyReportPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.MonthlyReport;

    /// <summary>The report rows in the base currency; the as-of date is today in the company time zone without curDt.</summary>
    [HttpGet(MonthlyReportRoutes.Report), Authorize(Policy = Screen)]
    public Task<MonthlyReportDto> Get([FromQuery] MonthlyReportQuery query, CancellationToken cancellationToken) =>
        service.ReportAsync(query, cancellationToken);

    [HttpGet(MonthlyReportRoutes.Report + MonthlyReportRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] MonthlyReportQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
