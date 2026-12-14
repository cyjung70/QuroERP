using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.Reports;

/// <summary>
/// Stock reconciliation (MM-UC-019): the rows as JSON or PDF. A user needs the screen's menu on a role
/// (ScreenPaths.StockReconciliation, BC-BR-214).
/// </summary>
[ApiController]
public sealed class StockReconciliationController(StockReconciliationService service, StockReconciliationPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.StockReconciliation;
    private const string Base = StockReconciliationRoutes.Base;

    /// <summary>Per item + warehouse the on-hand, ledger balance and difference, and per item the item's on-hand and warehouse sum (MM-BR-605).</summary>
    [HttpGet(Base), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<StockReconciliationRowDto>> Search([FromQuery] StockReconciliationQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    [HttpGet(Base + StockReconciliationRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] StockReconciliationQuery query, CancellationToken cancellationToken)
    {
        var file = await print.RenderAsync(query, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
