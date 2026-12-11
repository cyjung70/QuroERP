using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.Reports;

/// <summary>
/// Vendor balance report (MM-UC-016) and its detail (MM-UC-023): the rows as JSON or PDF. The detail is a view of the same screen,
/// so a user needs the report's menu on a role for both (ScreenPaths.VendorBalanceReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class VendorBalanceController(VendorBalanceService service, VendorBalancePrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.VendorBalanceReport;
    private const string Summary = VendorBalanceRoutes.Summary;
    private const string Detail = VendorBalanceRoutes.Detail;

    /// <summary>One row per document currency and vendor (MM-BR-978, MM-BR-981).</summary>
    [HttpGet(Summary), Authorize(Policy = Screen)]
    public Task<VendorBalanceReportDto<VendorBalanceRowDto>> GetSummary(
        [FromQuery] VendorBalanceQuery query, CancellationToken cancellationToken) =>
        service.SummaryAsync(query, cancellationToken);

    [HttpGet(Summary + VendorBalanceRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryPdf([FromQuery] VendorBalanceQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>One row per supplier invoice with a balance, of the given vendors or every vendor of the conditions (MM-BR-975).</summary>
    [HttpGet(Detail), Authorize(Policy = Screen)]
    public Task<VendorBalanceReportDto<VendorBalanceDetailRowDto>> GetDetail(
        [FromQuery] VendorBalanceQuery query, CancellationToken cancellationToken) =>
        service.DetailAsync(query, cancellationToken);

    [HttpGet(Detail + VendorBalanceRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailPdf([FromQuery] VendorBalanceQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
