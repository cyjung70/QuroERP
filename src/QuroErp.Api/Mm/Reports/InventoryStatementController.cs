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
/// Inventory statement (MM-UC-014) and its detail by item (MM-UC-015): the rows as JSON, PDF or XLSX. A user needs the report's
/// menu on a role (ScreenPaths.InventoryStatementReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class InventoryStatementController(InventoryStatementService service, InventoryStatementPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.InventoryStatementReport;
    private const string Summary = InventoryStatementRoutes.Summary;
    private const string Detail = InventoryStatementRoutes.Detail;

    /// <summary>One row per item class (MM-BR-657).</summary>
    [HttpGet(Summary), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<InventoryStatementRowDto>> GetSummary([FromQuery] InventoryStatementQuery query, CancellationToken cancellationToken) =>
        service.SummaryAsync(query, cancellationToken);

    [HttpGet(Summary + InventoryStatementRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryPdf([FromQuery] InventoryStatementQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(Summary + InventoryStatementRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> SummaryXlsx([FromQuery] InventoryStatementQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: false, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>One row per item of one item class (MM-BR-658). 400 Common-E-005 without an item class.</summary>
    [HttpGet(Detail), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<InventoryStatementRowDto>> GetDetail([FromQuery] InventoryStatementQuery query, CancellationToken cancellationToken) =>
        service.DetailAsync(query, cancellationToken);

    [HttpGet(Detail + InventoryStatementRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailPdf([FromQuery] InventoryStatementQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(Detail + InventoryStatementRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> DetailXlsx([FromQuery] InventoryStatementQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, detail: true, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
