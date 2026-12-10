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
/// KR purchase VAT report (MM-UC-029, MM-BR-982): the rows as JSON, the vendor tax invoice rows as CSV and the report as PDF. A user
/// needs the report's menu on a role (ScreenPaths.VatPurchaseReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class VatPurchaseController(VatPurchaseService service, VatPurchasePrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.VatPurchaseReport;

    /// <summary>Per business place the taxable, zero rate and exempt amounts, and per vendor the tax invoices (MM-BR-982).</summary>
    [HttpGet(VatPurchaseRoutes.Base), Authorize(Policy = Screen)]
    public Task<VatPurchaseReportDto> Get([FromQuery] VatPurchaseQuery query, CancellationToken cancellationToken) =>
        service.ReportAsync(query, cancellationToken);

    /// <summary>The vendor tax invoice rows as CSV, titles in the user's language.</summary>
    [HttpGet(VatPurchaseRoutes.Csv), Authorize(Policy = Screen)]
    public async Task<IActionResult> Csv([FromQuery] VatPurchaseQuery query, CancellationToken cancellationToken) =>
        Download(await print.CsvAsync(query, CultureInfo.CurrentUICulture, cancellationToken));

    [HttpGet(VatPurchaseRoutes.Pdf), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] VatPurchaseQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
