using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/monthly-average-sales and -detail (TASK-SD-028, TASK-SD-029, SD-UC-023, SD-UC-024): the screen permission,
/// the rows, the conditions passed on, the item class the detail needs and the XLSX of the same rows (SD-BR-969). The rules are
/// covered by MonthlyAverageSalesReportTests and on real PostgreSQL by MonthlyAverageSalesRepositoryTests.
/// </summary>
public class MonthlyAverageSalesApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Summary = MonthlyAverageSalesRoutes.Summary;
    private const string Detail = MonthlyAverageSalesRoutes.Detail;
    private const string CurDt = "curDt=2026-12-01";

    private InMemoryMonthlyAverageSalesRepository Repository =>
        (InMemoryMonthlyAverageSalesRepository)factory.Services.GetRequiredService<IMonthlyAverageSalesRepository>();

    [Fact, Trait("Id", "SD-UT-967"), Trait("Rule", "SD-BR-967")]
    public async Task Summary_ReturnsOneRowPerItemClass_WithTheAverageSinceTheFirstInvoice()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<MonthlyAverageSalesRowDto>>($"{Summary}?{CurDt}&itemClass=HW");

        // The first invoice is 30 days back, so the average is the 365-day sum; the summary ignores an item class
        rows!.Select(r => (r.ItemClass, r.ItemId, r.ThisYearQty, r.ThisYearAmt, r.AvgQty, r.AvgAmt, r.Qty14, r.Amt365))
            .Should().Equal(("FR", (long?)null, 1m, 5m, 1m, 5m, 1m, 5m), ("HW", null, 12m, 106m, 12m, 106m, 12m, 106m));
        Repository.Last.Should().Be((new DateOnly(2025, 12, 2), new DateOnly(2026, 12, 1), (string?)null));
    }

    [Fact, Trait("Id", "SD-UC-023-T02"), Trait("Rule", "SD-BR-967")]
    public async Task WithoutADate_TheReportDateIsToday_AndThePeriodItsLast365Days()
    {
        var client = await factory.AdminAsync();

        await client.GetFromJsonAsync<List<MonthlyAverageSalesRowDto>>(Summary);

        var last = Repository.Last!.Value;
        last.To.DayNumber.Should().BeCloseTo(DateOnly.FromDateTime(DateTime.Today).DayNumber, 1);
        last.From.Should().Be(new[] { new DateOnly(last.To.Year, 1, 1), last.To.AddDays(-364) }.Min());
    }

    [Fact, Trait("Id", "SD-UT-968"), Trait("Rule", "SD-BR-968")]
    public async Task Detail_ReturnsTheItemsOfTheClass_AndNeedsAnItemClass()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<MonthlyAverageSalesRowDto>>($"{Detail}?{CurDt}&itemClass=HW");
        using var response = await client.GetAsync($"{Detail}?{CurDt}");

        rows!.Select(r => (r.ItemCd, r.ItemName, r.ThisYearQty, r.AvgAmt)).Should().Equal(("BOLT", "Hex Bolt", 10m, 100m), ("NUT", "Nut", 2m, 6m));
        Repository.Last!.Value.ItemClass.Should().Be("HW");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("Common-E-005");
        problem.GetProperty("args")[0].GetString().Should().Be("itemClass");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();
        string[] paths =
        [
            Summary, Summary + MonthlyAverageSalesRoutes.PdfSuffix, Summary + MonthlyAverageSalesRoutes.XlsxSuffix,
            Detail, Detail + MonthlyAverageSalesRoutes.PdfSuffix, Detail + MonthlyAverageSalesRoutes.XlsxSuffix,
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

        using var summary = await client.GetAsync($"{Summary}{MonthlyAverageSalesRoutes.XlsxSuffix}?{CurDt}");
        using var detail = await client.GetAsync($"{Detail}{MonthlyAverageSalesRoutes.XlsxSuffix}?{CurDt}&itemClass=HW");

        summary.StatusCode.Should().Be(HttpStatusCode.OK);
        summary.Content.Headers.ContentType!.MediaType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        summary.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("monthly-average-sales.xlsx");
        detail.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("monthly-average-sales-detail.xlsx");
        using var summaryBook = new XLWorkbook(new MemoryStream(await summary.Content.ReadAsByteArrayAsync()));
        summaryBook.Worksheets.Single().CellsUsed().Select(c => c.GetString()).Should().Contain(["FR", "HW"]);
        using var detailBook = new XLWorkbook(new MemoryStream(await detail.Content.ReadAsByteArrayAsync()));
        detailBook.Worksheets.Single().CellsUsed().Select(c => c.GetString()).Should().Contain(["BOLT", "Hex Bolt", "NUT"]);
    }
}
