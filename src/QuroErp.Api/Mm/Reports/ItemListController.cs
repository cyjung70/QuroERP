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
/// Item stock list (MM-UC-009): the rows as JSON, PDF or XLSX with the same conditions and columns (MM-BR-651 to MM-BR-653). A user
/// needs the report's menu on a role (ScreenPaths.ItemListReport, BC-BR-214).
/// </summary>
[ApiController]
public sealed class ItemListController(ItemListService service, ItemListPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.ItemListReport;
    private const string Route = ItemListRoutes.Base;

    /// <summary>The items of the conditions, item class then item code, at most Rows (default 2000).</summary>
    [HttpGet(Route), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<ItemListRowDto>> Get([FromQuery] ItemListQuery query, CancellationToken cancellationToken) =>
        service.RowsAsync(query, cancellationToken);

    [HttpGet(Route + ItemListRoutes.PdfSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Pdf([FromQuery] ItemListQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, pdf: true, CultureInfo.CurrentUICulture, cancellationToken));

    /// <summary>MM-BR-653: the same conditions and columns as an Excel file.</summary>
    [HttpGet(Route + ItemListRoutes.XlsxSuffix), Authorize(Policy = Screen)]
    public async Task<IActionResult> Xlsx([FromQuery] ItemListQuery query, CancellationToken cancellationToken) =>
        Download(await print.RenderAsync(query, pdf: false, CultureInfo.CurrentUICulture, cancellationToken));

    private FileContentResult Download(PrintFile file) => File(file.Content, file.ContentType, file.FileName);
}
