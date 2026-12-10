using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.Reports;

/// <summary>
/// Vendor transaction report (MM-UC-027): one vendor's documents of a period as JSON or PDF (MM-BR-976). 400 Common-E-005 without
/// vendorId, 404 Common-E-006 when the company has no such vendor.
/// </summary>
[ApiController]
public sealed class VendorTransactionController(VendorTransactionService service, VendorTransactionPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.VendorTransactionReport;

    /// <summary>The purchase orders, goods receipts, supplier invoices, vendor returns and payments, latest first (MM-BR-976).</summary>
    [HttpGet(VendorTransactionRoutes.Base), Authorize(Policy = Screen)]
    public Task<VendorTransactionReportDto> Get([FromQuery] VendorTransactionQuery query, CancellationToken cancellationToken) =>
        service.ReportAsync(query, cancellationToken);

    [HttpGet(VendorTransactionRoutes.Base + VendorTransactionRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] VendorTransactionQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
