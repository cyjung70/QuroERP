using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.Reports;

/// <summary>
/// AP aging report (MM-UC-021): the rows as JSON or PDF, for a user with the report's menu on a role (ScreenPaths.ApAgingReport,
/// BC-BR-214). 400 SD-E-802 when the bucket days are not 1 to 365 (MM-BR-972).
/// </summary>
[ApiController]
public sealed class ApAgingController(ApAgingService service, ApAgingPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.ApAgingReport;

    /// <summary>One row per document currency and vendor with the totals (MM-BR-973, MM-BR-981).</summary>
    [HttpGet(ApAgingRoutes.Summary), Authorize(Policy = Screen)]
    public Task<ApAgingReportDto> GetSummary([FromQuery] ApAgingQuery query, CancellationToken cancellationToken) =>
        service.SummaryAsync(query, cancellationToken);

    [HttpGet(ApAgingRoutes.Summary + ApAgingRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryPdf([FromQuery] ApAgingQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
