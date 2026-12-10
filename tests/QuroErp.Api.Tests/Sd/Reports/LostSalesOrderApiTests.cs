using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/lost-sales-order and -detail (TASK-SD-013, SD-UC-008, SD-UC-009): the screen permission, the rows, the
/// conditions passed on and the XLSX of the same rows (SD-BR-969). The rules are covered by LostSalesOrderReportTests and on real
/// PostgreSQL by LostSalesOrderRepositoryTests.
/// </summary>
public class LostSalesOrderApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Summary = LostSalesOrderRoutes.Summary;
    private const string Detail = LostSalesOrderRoutes.Detail;
    private const string Period = "fromDt=2026-11-28&toDt=2026-12-05";

    private InMemoryLostSalesOrderRepository Repository =>
        (InMemoryLostSalesOrderRepository)factory.Services.GetRequiredService<ILostSalesOrderRepository>();

    [Fact, Trait("Id", "SD-UT-962"), Trait("Rule", "SD-BR-962")]
    public async Task Summary_ReturnsOneRowPerItemClass_AndPassesTheConditionsOn()
    {
        var client = await factory.AdminAsync();

        var all = await client.GetFromJsonAsync<List<LostSalesOrderRowDto>>($"{Summary}?{Period}");
        await client.GetFromJsonAsync<List<LostSalesOrderRowDto>>(
            $"{Summary}?{Period}&itemType=INVENTORY&itemClass=HW&validFlag=y&itemCd=bo");

        all!.Select(r => (r.ItemClass, r.SoQty, r.SoAmt, r.SalesQty, r.SalesAmt, r.LostQty, r.LostAmt))
            .Should().Equal(("EL", 2m, 60m, 0m, 0m, 2m, 60m), ("HW", 10m, 1000m, 4m, 400m, 6m, 600m));
        // The summary ignores the start of the item code; the use flag is Y or N
        Repository.LastFilter.Should().Be(new LostOrderFilter(new(2026, 11, 28), new(2026, 12, 5), "INVENTORY", "HW", "Y", null));
    }

    [Fact, Trait("Id", "SD-UC-008-T02"), Trait("Id", "SD-UC-009-T02"), Trait("Rule", "SD-BR-962")]
    public async Task WithoutConditions_ThePeriodIsTheLast7Days_AndEveryItem()
    {
        var client = await factory.AdminAsync();

        await client.GetFromJsonAsync<List<LostSalesOrderRowDto>>($"{Summary}?validFlag=ALL");

        Repository.LastFilter!.To.Should().Be(Repository.LastFilter.From.AddDays(7));
        Repository.LastFilter.Should().Match<LostOrderFilter>(f => f.ItemType == null && f.ItemClass == null && f.Valid == null);
    }

    [Fact, Trait("Id", "SD-UT-963"), Trait("Rule", "SD-BR-963")]
    public async Task Detail_ReturnsTheLostLines_WithTheItemCodePrefixInUpperCase()
    {
        var client = await factory.AdminAsync();

        var bolt = await client.GetFromJsonAsync<List<LostSalesOrderDetailRowDto>>($"{Detail}?{Period}&itemCd=bo");
        var every = await client.GetFromJsonAsync<List<LostSalesOrderDetailRowDto>>($"{Detail}?{Period}");

        bolt!.Select(r => (r.ItemClass, r.ItemCd, r.SoNo, r.CName, r.OnhandQty, r.SoQty, r.ShippedQty, r.LostQty, r.SoPrc, r.LostAmt))
            .Should().Equal(("HW", "BOLT", "SO0000001", "ALPHA TRADING", 25m, 10m, 4m, 6m, 100m, 600m));
        every!.Select(r => r.ItemClass).Should().Equal("EL", "HW");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();
        string[] paths =
        [
            Summary, Summary + LostSalesOrderRoutes.PdfSuffix, Summary + LostSalesOrderRoutes.XlsxSuffix,
            Detail, Detail + LostSalesOrderRoutes.PdfSuffix, Detail + LostSalesOrderRoutes.XlsxSuffix,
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

        using var summary = await client.GetAsync($"{Summary}{LostSalesOrderRoutes.XlsxSuffix}?{Period}");
        using var detail = await client.GetAsync($"{Detail}{LostSalesOrderRoutes.XlsxSuffix}?{Period}&itemClass=HW");

        summary.StatusCode.Should().Be(HttpStatusCode.OK);
        summary.Content.Headers.ContentType!.MediaType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        summary.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("lost-sales-order.xlsx");
        detail.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("lost-sales-order-detail.xlsx");
        using var summaryBook = new XLWorkbook(new MemoryStream(await summary.Content.ReadAsByteArrayAsync()));
        summaryBook.Worksheets.Single().CellsUsed().Select(c => c.GetString()).Should().Contain(["EL", "HW"]);
        using var detailBook = new XLWorkbook(new MemoryStream(await detail.Content.ReadAsByteArrayAsync()));
        detailBook.Worksheets.Single().CellsUsed().Select(c => c.GetString()).Should().Contain(["SO0000001", "BOLT", "ALPHA TRADING"])
            .And.NotContain("CABLE");
    }
}
