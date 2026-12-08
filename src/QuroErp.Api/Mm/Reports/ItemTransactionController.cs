using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.Reports;

/// <summary>
/// Item transaction report (MM-UC-025): an item's documents in a period as JSON or PDF (MM-BR-819). A user needs the report's menu
/// on a role (ScreenPaths.ItemTransactionReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class ItemTransactionController(ItemTransactionService service, ItemTransactionPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.ItemTransactionReport;

    /// <summary>The rows, newest first. 400 Common-E-005 without itemId, Common-E-002 when from is after to.</summary>
    [HttpGet(ItemTransactionRoutes.Base), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<ItemTransactionRowDto>> Get([FromQuery] ItemTransactionQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(query, cancellationToken);

    /// <summary>The same rows as PDF.</summary>
    [HttpGet(ItemTransactionRoutes.Base + ItemTransactionRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] ItemTransactionQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
