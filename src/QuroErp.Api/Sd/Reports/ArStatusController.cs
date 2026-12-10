using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.Reports;

/// <summary>
/// AR status report (SD-UC-034): the open invoices and Credit Memos as JSON or PDF, for a user with the report's menu on a role
/// (ScreenPaths.ArStatusReport, BC-BR-214). 400 SD-E-802 when the bucket days are not 1 to 365 (SD-BR-802).
/// </summary>
[ApiController]
public sealed class ArStatusController(ArStatusService service, ArStatusPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.ArStatusReport;

    /// <summary>One row per document with a balance on the as-of date, with the totals (SD-BR-804, SD-BR-821).</summary>
    [HttpGet(ArStatusRoutes.Lines), Authorize(Policy = Screen)]
    public Task<ArStatusReportDto> GetLines([FromQuery] ArStatusQuery query, CancellationToken cancellationToken) =>
        service.LinesAsync(query, cancellationToken);

    [HttpGet(ArStatusRoutes.Lines + ArStatusRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> LinesPdf([FromQuery] ArStatusQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
