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
/// Inventory aging (MM-UC-012) and its detail by item (MM-UC-013): the rows as JSON or PDF. A user needs the report's menu on a role
/// (ScreenPaths.InventoryAgingReport, BC-BR-214). 400 MM-E-655 when the term days are less than 1.
/// </summary>
[ApiController]
public sealed class InventoryAgingController(InventoryAgingService service, InventoryAgingPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.InventoryAgingReport;
    private const string Summary = InventoryAgingRoutes.Summary;
    private const string Detail = InventoryAgingRoutes.Detail;

    /// <summary>One row per item class (MM-BR-655).</summary>
    [HttpGet(Summary), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<InventoryAgingRowDto>> GetSummary([FromQuery] InventoryAgingQuery query, CancellationToken cancellationToken) =>
        service.SummaryAsync(query, cancellationToken);

    [HttpGet(Summary + InventoryAgingRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryPdf([FromQuery] InventoryAgingQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>One row per item of one item class (MM-BR-656). 400 Common-E-005 without an item class.</summary>
    [HttpGet(Detail), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<InventoryAgingRowDto>> GetDetail([FromQuery] InventoryAgingQuery query, CancellationToken cancellationToken) =>
        service.DetailAsync(query, cancellationToken);

    [HttpGet(Detail + InventoryAgingRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailPdf([FromQuery] InventoryAgingQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
