using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/monthly and .pdf (TASK-SD-052, SD-UC-043): the screen permission, the periods and the rows of an as-of date.
/// The rules are covered by MonthlyReportTests and on real PostgreSQL by MonthlyReportRepositoryTests.
/// </summary>
public class MonthlyReportApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Report = MonthlyReportRoutes.Report;

    private InMemoryMonthlyReportRepository Repository =>
        (InMemoryMonthlyReportRepository)factory.Services.GetRequiredService<IMonthlyReportRepository>();

    [Fact, Trait("Id", "SD-UT-811"), Trait("Id", "SD-UC-043-T01"), Trait("Rule", "SD-BR-811")]
    public async Task Report_GivesEveryItem_ForThisYear_TheMonthBeforeLast_LastMonth_AndThisMonth()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<MonthlyReportDto>($"{Report}?curDt=2026-12-15");

        report!.CurDt.Should().Be(new DateOnly(2026, 12, 15));
        report.BaseCurrencyCode.Should().Be("KRW");
        (report.YearFrom, report.M2From, report.M2To, report.PrevFrom, report.PrevTo, report.ThisFrom).Should().Be(
            (new DateOnly(2026, 1, 1), new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), new DateOnly(2026, 11, 1),
                new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 1)));
        report.Rows.Select(r => (r.Item, r.ThisYear, r.M2Month, r.PrevMonth, r.ThisMonth)).Should().Equal(
            ("Sales", 1479m, 500m, -20m, 999m),
            ("Invoice", 1499m, 500m, 0m, 999m),
            ("CreditMemo", -20m, 0m, -20m, 0m),
            ("AppliedCredit", 20m, 0m, 20m, 0m),
            ("GoodsReceipt", 300m, 0m, 0m, 300m),
            ("ApBalance", 1029m, 500m, 1369m, 1029m),
            ("Payment", 160m, 0m, 160m, 0m),
            ("Inventory", 0m, 1000m, 1200m, 0m),
            ("ArBalance", 1369m, 500m, 1369m, 1369m),
            ("Receipt", 190m, 0m, 0m, 150m));
        Repository.LastPeriod.Should().Be((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 15)));
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Rule", "SD-BR-811")]
    public async Task InJanuary_TheMonthsOfLastYearAreRead()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<MonthlyReportDto>($"{Report}?curDt=2027-01-10");

        report!.M2From.Should().Be(new DateOnly(2026, 11, 1));
        report.Rows.Single(r => r.Item == "Invoice").Should().Be(new MonthlyReportRowDto("Invoice", 0m, 0m, 999m, 0m));
        Repository.LastPeriod.Should().Be((new DateOnly(2026, 11, 1), new DateOnly(2027, 1, 10)));
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();
        string[] paths = [Report + "?curDt=2026-12-15", Report + MonthlyReportRoutes.PdfSuffix + "?curDt=2026-12-15"];

        foreach (var path in paths)
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Report)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
