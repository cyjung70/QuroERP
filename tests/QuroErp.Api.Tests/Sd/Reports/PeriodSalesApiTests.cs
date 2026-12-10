using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/period-sales-by-* (TASK-SD-024, SD-UC-019 and the reports merged into it): every row basis's route, the
/// screen permission and the default year. The rules are covered by PeriodSalesReportTests and on real PostgreSQL by
/// PeriodSalesRepositoryTests.
/// </summary>
public class PeriodSalesApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private InMemoryPeriodSalesRepository Repository =>
        (InMemoryPeriodSalesRepository)factory.Services.GetRequiredService<IPeriodSalesRepository>();

    [Fact, Trait("Id", "SD-UT-966"), Trait("Id", "SD-UC-019-T01"), Trait("Rule", "SD-BR-966")]
    public async Task EveryRowBasis_HasItsRoute_AndTheSameNetTotal()
    {
        var client = await factory.AdminAsync();

        foreach (var view in Enum.GetValues<PeriodSalesView>())
        {
            var rows = await client.GetFromJsonAsync<List<PeriodSalesRowDto>>($"{PeriodSalesRoutes.Of(view)}?yyyy=2026");

            rows!.Sum(r => r.NetAmt).Should().Be(250m, view.ToString());
            rows!.Sum(r => r.CreditAmt).Should().Be(50m, view.ToString());
        }
    }

    [Fact, Trait("Id", "SD-UT-965"), Trait("Id", "SD-UC-019-T01"), Trait("Rule", "SD-BR-965")]
    public async Task ByCustomerRegionClass_GivesSalesAndCreditPerMonth()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<PeriodSalesRowDto>>($"{PeriodSalesRoutes.CustomerRegionClass}?yyyy=2026");

        rows!.Select(r => (r.CName, r.State, r.Class, r.SalesAmt, r.CreditAmt, r.NetAmt)).Should().Equal(
            ("ALPHA TRADING", "CA", "BOLT", 200m, 0m, 200m), ("ALPHA TRADING", "CA", "NUT", 100m, 0m, 100m),
            ("BETA STORES", null, "BOLT", 0m, 50m, -50m));
        rows![0].MonthSalesAmts.Should().HaveCount(12).And.StartWith(200m);
        rows![2].MonthCreditAmts[2].Should().Be(50m);
    }

    [Fact, Trait("Id", "SD-UC-019-T02"), Trait("Rule", "SD-BR-965")]
    public async Task WithoutAYear_TheYearIsThisYear()
    {
        var client = await factory.AdminAsync();

        await client.GetFromJsonAsync<List<PeriodSalesRowDto>>(PeriodSalesRoutes.Rep);

        var (from, to) = Repository.LastPeriod!.Value;
        (from.Month, from.Day, to.Month, to.Day).Should().Be((1, 1, 12, 31));
        to.Year.Should().Be(from.Year).And.BeInRange(DateTime.Today.Year - 1, DateTime.Today.Year + 1);
    }

    [Fact, Trait("Id", "SD-UT-965"), Trait("Rule", "SD-BR-965")]
    public async Task AYearOutOfRange_Returns400()
    {
        var client = await factory.AdminAsync();

        (await client.GetAsync($"{PeriodSalesRoutes.Region}?yyyy=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var view in Enum.GetValues<PeriodSalesView>())
        {
            var path = PeriodSalesRoutes.Of(view);
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
            (await client.GetAsync(path + PeriodSalesRoutes.PdfSuffix)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(PeriodSalesRoutes.Class)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
