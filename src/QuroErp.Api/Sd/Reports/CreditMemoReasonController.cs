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
/// Credit Memo reason report (SD-UC-010): the rows as JSON, PDF or XLSX (SD-BR-964, SD-BR-969). A user needs the report's menu on
/// a role (ScreenPaths.CreditMemoReasonReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class CreditMemoReasonController(CreditMemoReasonService service, CreditMemoReasonPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.CreditMemoReasonReport;
    private const string Route = CreditMemoReasonRoutes.Base;

    /// <summary>One row per customer (SD-BR-964).</summary>
    [HttpGet(Route), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<CreditMemoReasonRowDto>> GetSummary([FromQuery] CreditMemoReasonQuery query, CancellationToken cancellationToken) =>
        service.SummaryAsync(query, cancellationToken);

    [HttpGet(Route + CreditMemoReasonRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryPdf([FromQuery] CreditMemoReasonQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(Route + CreditMemoReasonRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryXlsx([FromQuery] CreditMemoReasonQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
