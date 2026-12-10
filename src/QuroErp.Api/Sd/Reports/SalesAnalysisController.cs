using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Sd.Reports;
using R = QuroErp.Contracts.Sd.Reports.SalesAnalysisRoutes;

namespace QuroErp.Api.Sd.Reports;

/// <summary>
/// Sales analysis (SD-UC-011 with SD-UC-012 to SD-UC-018 and SD-UC-022 as its views): the rows of each view as JSON, PDF or XLSX
/// (SD-BR-969). Every view belongs to the one screen, so a user needs that screen's menu on a role (ScreenPaths.SalesAnalysisReport,
/// BC-BR-214).
/// </summary>
[ApiController]
public sealed class SalesAnalysisController(SalesAnalysisService service, SalesAnalysisPrintService print) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.SalesAnalysisReport;
    private const string Pdf = R.PdfSuffix;
    private const string Xlsx = R.XlsxSuffix;

    private static readonly Dictionary<string, SalesAnalysisView> Views = new(StringComparer.OrdinalIgnoreCase)
    {
        [R.Customer] = SalesAnalysisView.Customer,
        [R.CustomerDetail] = SalesAnalysisView.CustomerDetail,
        [R.Item] = SalesAnalysisView.Item,
        [R.Item2] = SalesAnalysisView.Item2,
        [R.ItemCustomer] = SalesAnalysisView.ItemCustomer,
        [R.ItemDetail] = SalesAnalysisView.ItemDetail,
        [R.Rep] = SalesAnalysisView.Rep,
        [R.RepDetail] = SalesAnalysisView.RepDetail,
        [R.Class] = SalesAnalysisView.Class,
    };

    /// <summary>Per customer and document type (SD-BR-952).</summary>
    [HttpGet(R.Customer), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesByCustomerRowDto>> Customer([FromQuery] SalesAnalysisQuery query, CancellationToken cancellationToken) =>
        service.CustomerAsync(query, cancellationToken);

    /// <summary>Per document of the chosen customers (SD-BR-953).</summary>
    [HttpGet(R.CustomerDetail), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesByCustomerDetailRowDto>> CustomerDetail([FromQuery] SalesAnalysisQuery query, CancellationToken cancellationToken) =>
        service.CustomerDetailAsync(query, cancellationToken);

    /// <summary>Per item class (SD-BR-956).</summary>
    [HttpGet(R.Item), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesByItemRowDto>> Item([FromQuery] SalesAnalysisQuery query, CancellationToken cancellationToken) =>
        service.ItemAsync(query, cancellationToken);

    /// <summary>Per item of one item class (SD-BR-957).</summary>
    [HttpGet(R.Item2), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesByItem2RowDto>> Item2([FromQuery] SalesAnalysisQuery query, CancellationToken cancellationToken) =>
        service.Item2Async(query, cancellationToken);

    /// <summary>Per sales line with its item and customer (SD-BR-958).</summary>
    [HttpGet(R.ItemCustomer), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesByItemCustomerRowDto>> ItemCustomer([FromQuery] SalesAnalysisQuery query, CancellationToken cancellationToken) =>
        service.ItemCustomerAsync(query, cancellationToken);

    /// <summary>Per sales line of one item (SD-BR-959).</summary>
    [HttpGet(R.ItemDetail), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesByItemDetailRowDto>> ItemDetail([FromQuery] SalesAnalysisQuery query, CancellationToken cancellationToken) =>
        service.ItemDetailAsync(query, cancellationToken);

    /// <summary>Per sales rep (SD-BR-954).</summary>
    [HttpGet(R.Rep), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesByRepRowDto>> Rep([FromQuery] SalesAnalysisQuery query, CancellationToken cancellationToken) =>
        service.RepAsync(query, cancellationToken);

    /// <summary>Per document by sales rep with subtotals (SD-BR-955).</summary>
    [HttpGet(R.RepDetail), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesByRepDetailRowDto>> RepDetail([FromQuery] SalesAnalysisQuery query, CancellationToken cancellationToken) =>
        service.RepDetailAsync(query, cancellationToken);

    /// <summary>Per item class, the months of one year (SD-BR-965, SD-BR-966).</summary>
    [HttpGet(R.Class), Authorize(Policy = Screen)]
    public Task<IReadOnlyList<SalesByClassRowDto>> Class([FromQuery] SalesAnalysisQuery query, CancellationToken cancellationToken) =>
        service.ClassAsync(query, cancellationToken);

    /// <summary>The view of the path as PDF.</summary>
    [HttpGet(R.Customer + Pdf), HttpGet(R.CustomerDetail + Pdf), HttpGet(R.Item + Pdf), HttpGet(R.Item2 + Pdf), HttpGet(R.ItemCustomer + Pdf),
     HttpGet(R.ItemDetail + Pdf), HttpGet(R.Rep + Pdf), HttpGet(R.RepDetail + Pdf), HttpGet(R.Class + Pdf), Authorize(Policy = Screen)]
    public Task<IActionResult> PrintPdf([FromQuery] SalesAnalysisQuery query, CancellationToken cancellationToken) =>
        DownloadAsync(query, pdf: true, cancellationToken);

    /// <summary>The view of the path as XLSX (SD-BR-969).</summary>
    [HttpGet(R.Customer + Xlsx), HttpGet(R.CustomerDetail + Xlsx), HttpGet(R.Item + Xlsx), HttpGet(R.Item2 + Xlsx), HttpGet(R.ItemCustomer + Xlsx),
     HttpGet(R.ItemDetail + Xlsx), HttpGet(R.Rep + Xlsx), HttpGet(R.RepDetail + Xlsx), HttpGet(R.Class + Xlsx), Authorize(Policy = Screen)]
    public Task<IActionResult> PrintXlsx([FromQuery] SalesAnalysisQuery query, CancellationToken cancellationToken) =>
        DownloadAsync(query, pdf: false, cancellationToken);

    private async Task<IActionResult> DownloadAsync(SalesAnalysisQuery query, bool pdf, CancellationToken cancellationToken)
    {
        var path = (Request.Path.Value ?? string.Empty).TrimStart('/');
        var route = path[..path.LastIndexOf('.')];
        var file = await print.RenderAsync(Views[route], query, pdf, CultureInfo.CurrentUICulture, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
