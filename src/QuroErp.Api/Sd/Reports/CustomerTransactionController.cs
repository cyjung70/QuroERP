using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.Reports;

/// <summary>
/// Customer transaction report (SD-UC-040): one customer's documents of a period as JSON or PDF (SD-BR-808). 400 Common-E-005
/// without customerId, 404 Common-E-006 when the company has no such customer.
/// </summary>
[ApiController]
public sealed class CustomerTransactionController(CustomerTransactionService service, CustomerTransactionPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.CustomerTransactionReport;

    /// <summary>The sales orders, invoices, Credit Memos and receipts by date, oldest first (SD-BR-808).</summary>
    [HttpGet(CustomerTransactionRoutes.Base), Authorize(Policy = Screen)]
    public Task<CustomerTransactionReportDto> Get([FromQuery] CustomerTransactionQuery query, CancellationToken cancellationToken) =>
        service.ReportAsync(query, cancellationToken);

    [HttpGet(CustomerTransactionRoutes.Base + CustomerTransactionRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] CustomerTransactionQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
