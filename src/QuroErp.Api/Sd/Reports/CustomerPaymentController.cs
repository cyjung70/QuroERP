using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.Reports;

/// <summary>
/// Customer payment list (SD-UC-037): the AR receipts of the period as JSON or PDF, for a user with the report's menu on a role
/// (ScreenPaths.CustomerPaymentReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class CustomerPaymentController(CustomerPaymentService service, CustomerPaymentPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.CustomerPaymentReport;

    /// <summary>The receipts by customer and receipt number with a total per currency (SD-BR-806).</summary>
    [HttpGet(CustomerPaymentRoutes.Lines), Authorize(Policy = Screen)]
    public Task<CustomerPaymentReportDto> GetLines([FromQuery] CustomerPaymentQuery query, CancellationToken cancellationToken) =>
        service.LinesAsync(query, cancellationToken);

    [HttpGet(CustomerPaymentRoutes.Lines + CustomerPaymentRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> LinesPdf([FromQuery] CustomerPaymentQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
