using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/open-sales-order and -detail (TASK-SD-011, SD-UC-006, SD-UC-007): the screen permission, the rows, the
/// conditions passed on and the XLSX of the same rows (SD-BR-969). The rules are covered by OpenSalesOrderReportTests and on real
/// PostgreSQL by OpenSalesOrderRepositoryTests.
/// </summary>
public class OpenSalesOrderApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Summary = OpenSalesOrderRoutes.Summary;
    private const string Detail = OpenSalesOrderRoutes.Detail;
    private const string Period = "fromDt=2026-11-28&toDt=2026-12-05";

    private InMemoryOpenSalesOrderRepository Repository =>
        (InMemoryOpenSalesOrderRepository)factory.Services.GetRequiredService<IOpenSalesOrderRepository>();

    [Fact, Trait("Id", "SD-UT-960"), Trait("Rule", "SD-BR-960")]
    public async Task Summary_ReturnsOneRowPerCustomer_WithTheNamePrefixInUpperCase()
    {
        var client = await factory.AdminAsync();

        var all = await client.GetFromJsonAsync<List<OpenSalesOrderRowDto>>($"{Summary}?{Period}");
        var alpha = await client.GetFromJsonAsync<List<OpenSalesOrderRowDto>>($"{Summary}?{Period}&cName=al&customerId=20");

        all!.Select(r => (r.CustomerId, r.CName, r.SoAmt, r.ShippedAmt, r.RemainAmt))
            .Should().Equal((10L, "ALPHA TRADING", 1000m, 400m, 600m), (20L, "BETA STORES", 30m, 0m, 30m));
        // The summary ignores a customer id
        alpha!.Select(r => r.CustomerId).Should().Equal(10L);
        Repository.LastFilter.Should().Be(new OpenOrderFilter(new(2026, 11, 28), new(2026, 12, 5), "AL", null));
    }

    [Fact, Trait("Id", "SD-UC-006-T02"), Trait("Rule", "SD-BR-960")]
    public async Task WithoutDates_ThePeriodIsTheLast7Days()
    {
        var client = await factory.AdminAsync();

        await client.GetFromJsonAsync<List<OpenSalesOrderRowDto>>(Summary);

        Repository.LastFilter!.To.Should().Be(Repository.LastFilter.From.AddDays(7));
    }

    [Fact, Trait("Id", "SD-UT-961"), Trait("Rule", "SD-BR-961")]
    public async Task Detail_ReturnsTheLinesStillToShip_OfOneCustomerOrEvery()
    {
        var client = await factory.AdminAsync();

        var alpha = await client.GetFromJsonAsync<List<OpenSalesOrderDetailRowDto>>($"{Detail}?{Period}&customerId=10");
        var every = await client.GetFromJsonAsync<List<OpenSalesOrderDetailRowDto>>($"{Detail}?{Period}");

        alpha!.Select(r => (r.SoNo, r.SoQty, r.ShippedQty, r.RemainQty, r.SoPrc, r.CurrencyCode, r.RemainAmt))
            .Should().Equal(("SO0000001", 10m, 4m, 6m, 100m, "USD", 600m));
        every!.Select(r => r.CustomerId).Should().Equal(10L, 20L);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();
        string[] paths =
        [
            Summary, Summary + OpenSalesOrderRoutes.PdfSuffix, Summary + OpenSalesOrderRoutes.XlsxSuffix,
            Detail, Detail + OpenSalesOrderRoutes.PdfSuffix, Detail + OpenSalesOrderRoutes.XlsxSuffix,
        ];

        foreach (var path in paths)
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Summary)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-969")]
    public async Task Xlsx_HasTheSameRowsAsTheScreen()
    {
        var client = await factory.AdminAsync();

        using var summary = await client.GetAsync($"{Summary}{OpenSalesOrderRoutes.XlsxSuffix}?{Period}");
        using var detail = await client.GetAsync($"{Detail}{OpenSalesOrderRoutes.XlsxSuffix}?{Period}&customerId=10");

        summary.StatusCode.Should().Be(HttpStatusCode.OK);
        summary.Content.Headers.ContentType!.MediaType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        summary.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("open-sales-order.xlsx");
        detail.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("open-sales-order-detail.xlsx");
        using var summaryBook = new XLWorkbook(new MemoryStream(await summary.Content.ReadAsByteArrayAsync()));
        summaryBook.Worksheets.Single().CellsUsed().Select(c => c.GetString()).Should().Contain(["ALPHA TRADING", "BETA STORES"]);
        using var detailBook = new XLWorkbook(new MemoryStream(await detail.Content.ReadAsByteArrayAsync()));
        detailBook.Worksheets.Single().CellsUsed().Select(c => c.GetString()).Should().Contain(["SO0000001", "BOLT", "ALPHA TRADING"]);
    }
}
