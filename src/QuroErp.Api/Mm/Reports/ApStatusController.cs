using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.Reports;

/// <summary>
/// AP status report (MM-UC-022): the open supplier invoices as JSON or PDF, for a user with the report's menu on a role
/// (ScreenPaths.ApStatusReport, BC-BR-214). 400 SD-E-802 when the bucket days are not 1 to 365 (MM-BR-972).
/// </summary>
[ApiController]
public sealed class ApStatusController(ApStatusService service, ApStatusPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.ApStatusReport;

    /// <summary>One row per supplier invoice with a balance on the as-of date, with the totals (MM-BR-974, MM-BR-981).</summary>
    [HttpGet(ApStatusRoutes.Lines), Authorize(Policy = Screen)]
    public Task<ApStatusReportDto> GetLines([FromQuery] ApStatusQuery query, CancellationToken cancellationToken) =>
        service.LinesAsync(query, cancellationToken);

    [HttpGet(ApStatusRoutes.Lines + ApStatusRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> LinesPdf([FromQuery] ApStatusQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
