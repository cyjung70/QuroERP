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
/// KR sales VAT report (SD-UC-050, SD-BR-983, SD-BR-984): the rows as JSON, the tax invoices as CSV and the report as PDF. A user
/// needs the report's menu on a role (ScreenPaths.VatSalesReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class VatSalesController(VatSalesService service, VatSalesPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.VatSalesReport;

    /// <summary>
    /// Per business place the taxable, zero rate and exempt amounts split into businesses and individuals, and per business customer
    /// the tax invoices (SD-BR-983).
    /// </summary>
    [HttpGet(VatSalesRoutes.Base), Authorize(Policy = Screen)]
    public Task<VatSalesReportDto> Get([FromQuery] VatSalesQuery query, CancellationToken cancellationToken) =>
        service.ReportAsync(query, cancellationToken);

    /// <summary>A row per tax invoice of the period (SD-BR-984), titles in the user's language. Nothing is sent electronically.</summary>
    [HttpGet(VatSalesRoutes.Csv), Authorize(Policy = Screen)]
    public async Task<IActionResult> Csv([FromQuery] VatSalesQuery query, CancellationToken cancellationToken) =>
        Download(await print.CsvAsync(query, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(VatSalesRoutes.Pdf), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] VatSalesQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
