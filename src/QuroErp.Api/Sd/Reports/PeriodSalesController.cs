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
/// Period sales report (SD-UC-019 and the reports merged into it): one route per row basis, the rows as JSON or PDF. Every row basis
/// is a view of the same screen, so a user needs the report's menu on a role for all (ScreenPaths.PeriodSalesReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class PeriodSalesController(PeriodSalesService service, PeriodSalesPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.PeriodSalesReport;
    private const string Pdf = PeriodSalesRoutes.PdfSuffix;

    /// <summary>Item class (SD-BR-966).</summary>
    [HttpGet(PeriodSalesRoutes.Class), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<PeriodSalesRowDto>> GetByClass([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(PeriodSalesView.Class, query, cancellationToken);

    [HttpGet(PeriodSalesRoutes.Class + Pdf), Authorize(Policy = Screen)]
    public Task<IActionResult> ByClassPdf([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        PdfAsync(PeriodSalesView.Class, query, cancellationToken);

    /// <summary>Customer, region and item class (SD-UC-019).</summary>
    [HttpGet(PeriodSalesRoutes.CustomerRegionClass), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<PeriodSalesRowDto>> GetByCustomerRegionClass(
        [FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(PeriodSalesView.CustomerRegionClass, query, cancellationToken);

    [HttpGet(PeriodSalesRoutes.CustomerRegionClass + Pdf), Authorize(Policy = Screen)]
    public Task<IActionResult> ByCustomerRegionClassPdf([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        PdfAsync(PeriodSalesView.CustomerRegionClass, query, cancellationToken);

    /// <summary>Region and item class.</summary>
    [HttpGet(PeriodSalesRoutes.RegionClass), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<PeriodSalesRowDto>> GetByRegionClass([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(PeriodSalesView.RegionClass, query, cancellationToken);

    [HttpGet(PeriodSalesRoutes.RegionClass + Pdf), Authorize(Policy = Screen)]
    public Task<IActionResult> ByRegionClassPdf([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        PdfAsync(PeriodSalesView.RegionClass, query, cancellationToken);

    /// <summary>Item class and region.</summary>
    [HttpGet(PeriodSalesRoutes.ClassRegion), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<PeriodSalesRowDto>> GetByClassRegion([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(PeriodSalesView.ClassRegion, query, cancellationToken);

    [HttpGet(PeriodSalesRoutes.ClassRegion + Pdf), Authorize(Policy = Screen)]
    public Task<IActionResult> ByClassRegionPdf([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        PdfAsync(PeriodSalesView.ClassRegion, query, cancellationToken);

    /// <summary>Customer.</summary>
    [HttpGet(PeriodSalesRoutes.Customer), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<PeriodSalesRowDto>> GetByCustomer([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(PeriodSalesView.Customer, query, cancellationToken);

    [HttpGet(PeriodSalesRoutes.Customer + Pdf), Authorize(Policy = Screen)]
    public Task<IActionResult> ByCustomerPdf([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        PdfAsync(PeriodSalesView.Customer, query, cancellationToken);

    /// <summary>Region: country and state.</summary>
    [HttpGet(PeriodSalesRoutes.Region), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<PeriodSalesRowDto>> GetByRegion([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(PeriodSalesView.Region, query, cancellationToken);

    [HttpGet(PeriodSalesRoutes.Region + Pdf), Authorize(Policy = Screen)]
    public Task<IActionResult> ByRegionPdf([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        PdfAsync(PeriodSalesView.Region, query, cancellationToken);

    /// <summary>The document's sales rep; documents without one are one row.</summary>
    [HttpGet(PeriodSalesRoutes.Rep), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<PeriodSalesRowDto>> GetByRep([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(PeriodSalesView.Rep, query, cancellationToken);

    [HttpGet(PeriodSalesRoutes.Rep + Pdf), Authorize(Policy = Screen)]
    public Task<IActionResult> ByRepPdf([FromQuery] PeriodSalesQuery query, CancellationToken cancellationToken) =>
        PdfAsync(PeriodSalesView.Rep, query, cancellationToken);

    private async Task<IActionResult> PdfAsync(PeriodSalesView view, PeriodSalesQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(view, query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
