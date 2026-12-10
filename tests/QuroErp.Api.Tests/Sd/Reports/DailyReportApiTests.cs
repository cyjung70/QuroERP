using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/daily and .pdf (TASK-SD-051, SD-UC-042): the screen permission, the rows, the date passed on and its default.
/// The rules are covered by DailyReportTests and on real PostgreSQL by DailyReportRepositoryTests.
/// </summary>
public class DailyReportApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Report = DailyReportRoutes.Report;

    private InMemoryDailyReportRepository Repository =>
        (InMemoryDailyReportRepository)factory.Services.GetRequiredService<IDailyReportRepository>();

    [Fact, Trait("Id", "SD-UT-810"), Trait("Id", "SD-UC-042-T01"), Trait("Id", "SD-UC-042-T02"), Trait("Rule", "SD-BR-810")]
    public async Task Report_GivesTheFiveTypesOfTheDay_InOrder()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<DailyReportDto>($"{Report}?curDt=2026-12-05");

        report!.CurDt.Should().Be(InMemoryDailyReportRepository.Day);
        report.Rows.Select(r => (r.TransType, r.TransNo, r.PartnerName, r.Amount)).Should().Equal(
            ("IV", "DN0000001", "ALPHA TRADING", 500m), ("CM", "CM0000001", "ALPHA TRADING", -30m),
            ("GR", "GR0000001", "ACME SUPPLY", 450m), ("PY", "AP0000001", "ACME SUPPLY", 300m), ("CR", "CR0000001", "ALPHA TRADING", 150m));
        report.Sales.Should().Equal(new DailyReportSalesDto(10, "ALPHA TRADING", "USD", 500m, -30m, 470m));
        report.Receipts.Select(r => r.TransNo).Should().Equal("CR0000001");
        Repository.LastDay.Should().Be(InMemoryDailyReportRepository.Day);
    }

    [Fact, Trait("Id", "SD-UT-810"), Trait("Id", "SD-UC-042-T02"), Trait("Rule", "SD-BR-810")]
    public async Task AnotherDay_GivesNoRows_AndWithoutADate_TheDayIsToday()
    {
        var client = await factory.AdminAsync();

        var other = await client.GetFromJsonAsync<DailyReportDto>($"{Report}?curDt=2026-12-04");
        other!.Rows.Should().BeEmpty();
        other.Sales.Should().BeEmpty();
        Repository.LastDay.Should().Be(new DateOnly(2026, 12, 4));

        var today = await client.GetFromJsonAsync<DailyReportDto>(Report);
        Repository.LastDay.Should().Be(today!.CurDt);
        today.CurDt.Should().BeOnOrAfter(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)))
            .And.BeOnOrBefore(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)));
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();
        string[] paths = [Report + "?curDt=2026-12-05", Report + DailyReportRoutes.PdfSuffix + "?curDt=2026-12-05"];

        foreach (var path in paths)
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Report)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
