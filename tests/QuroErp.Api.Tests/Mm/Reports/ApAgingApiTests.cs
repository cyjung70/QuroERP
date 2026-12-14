using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/reports/ap-aging (TASK-MM-032, MM-UC-021): the screen permission, the rows and totals, the conditions passed on and
/// the bucket days check (MM-BR-972). The rules are covered by ApAgingReportTests and on real PostgreSQL by ApAgingRepositoryTests.
/// </summary>
public class ApAgingApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Summary = ApAgingRoutes.Summary;
    private const string AsOf = "curDt=2026-12-05";

    private InMemoryApAgingRepository Repository => (InMemoryApAgingRepository)factory.Services.GetRequiredService<IApAgingRepository>();

    [Fact, Trait("Id", "MM-UT-973"), Trait("Id", "MM-UT-981"), Trait("Id", "MM-UC-021-T02"), Trait("Rule", "MM-BR-981")]
    public async Task Summary_GivesARowPerCurrencyAndVendor_TheCurrencyTotals_AndTheBaseTotal()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<ApAgingReportDto>($"{Summary}?{AsOf}");

        report!.Days.Should().Be(30);
        report.CurDt.Should().Be(new DateOnly(2026, 12, 5));
        report.Rows.Select(r => (r.CurrencyCode, r.VName, r.Amounts.BalAmt, r.Amounts.OneAmt, r.Amounts.TwoAmt, r.Amounts.CurAmt)).Should().Equal(
            ("KRW", "MAPLE SUPPLY", 1_350_000m, 1_350_000m, 0m, 0m),
            ("USD", "MAPLE SUPPLY", 340m, 0m, 340m, 0m),
            ("USD", "OAK PARTS", 30m, 0m, 0m, 30m));
        report.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.BalAmt)).Should().Equal(("KRW", 1_350_000m), ("USD", 370m));
        report.BaseTotal.BalAmt.Should().Be(1369m);
    }

    [Fact, Trait("Id", "MM-UT-972"), Trait("Rule", "MM-BR-972")]
    public async Task TheBucketDays_MoveTheBuckets_AndTheAsOfDateIsPassedOn()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<ApAgingReportDto>($"{Summary}?{AsOf}&days=10");

        // 34 days past due with N = 10: over 30
        report!.Rows.Single(r => r.CurrencyCode == "USD" && r.VName == "MAPLE SUPPLY").Amounts.FourAmt.Should().Be(340m);
        Repository.LastAsOf.Should().Be(new DateOnly(2026, 12, 5));
    }

    [Theory, Trait("Id", "MM-UT-972"), Trait("Rule", "MM-BR-972")]
    [InlineData(Summary + "?days=0"), InlineData(Summary + "?days=366"), InlineData(Summary + ".pdf?days=0")]
    public async Task BucketDaysOutOf1To365_Return400_SDE802(string path)
    {
        var client = await factory.AdminAsync();

        var response = await client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("SD-E-802");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Summary, Summary + ApAgingRoutes.PdfSuffix })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Summary)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
