using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/ar-aging and -detail (TASK-SD-041, SD-UC-032, SD-UC-033): the screen permission, the rows and totals, the
/// conditions passed on and the bucket days check (SD-BR-802). The rules are covered by ArAgingReportTests and on real PostgreSQL
/// by ArAgingRepositoryTests.
/// </summary>
public class ArAgingApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Summary = ArAgingRoutes.Summary;
    private const string Detail = ArAgingRoutes.Detail;
    private const string AsOf = "curDt=2026-12-05";

    private InMemoryArAgingRepository Repository => (InMemoryArAgingRepository)factory.Services.GetRequiredService<IArAgingRepository>();

    [Fact, Trait("Id", "SD-UT-803"), Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public async Task Summary_GivesARowPerCurrencyAndCustomer_TheCurrencyTotals_AndTheBaseTotal()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<ArAgingReportDto<ArAgingRowDto>>($"{Summary}?{AsOf}");

        report!.Days.Should().Be(30);
        report.Rows.Select(r => (r.CurrencyCode, r.CName, r.Amounts.BalAmt, r.Amounts.OneAmt, r.Amounts.TwoAmt, r.Amounts.CurAmt)).Should().Equal(
            ("KRW", "ALPHA TRADING", 1_350_000m, 1_350_000m, 0m, 0m),
            ("USD", "ALPHA TRADING", 340m, 0m, 340m, 0m),
            ("USD", "BETA STORES", 30m, 0m, 0m, 30m));
        report.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.BalAmt)).Should().Equal(("KRW", 1_350_000m), ("USD", 370m));
        report.BaseTotal.BalAmt.Should().Be(1369m);
    }

    [Fact, Trait("Id", "SD-UT-802"), Trait("Rule", "SD-BR-802")]
    public async Task TheBucketDays_MoveTheBuckets_AndTheConditionsArePassedOn()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<ArAgingReportDto<ArAgingRowDto>>($"{Summary}?{AsOf}&days=10&currencyCode=usd&customerId=20");

        // 34 days past due with N = 10: over 30; the summary ignores a customer id
        report!.Rows.Select(r => (r.CName, r.Amounts.FourAmt, r.Amounts.CurAmt)).Should().Equal(("ALPHA TRADING", 340m, 0m), ("BETA STORES", 0m, 30m));
        Repository.LastFilter.Should().Be(new ArAgingFilter(new(2026, 12, 5), "USD", null));
    }

    [Theory, Trait("Id", "SD-UT-802"), Trait("Rule", "SD-BR-802")]
    [InlineData(Summary + "?days=0"), InlineData(Summary + "?days=366"), InlineData(Detail + "?days=0")]
    public async Task BucketDaysOutOf1To365_Return400_SDE802(string path)
    {
        var client = await factory.AdminAsync();

        var response = await client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("SD-E-802");
    }

    [Fact, Trait("Id", "SD-UT-803"), Trait("Id", "SD-UC-033-T01"), Trait("Rule", "SD-BR-803")]
    public async Task Detail_ReturnsTheDocumentsOfOneCustomer_WithTheirAge()
    {
        var client = await factory.AdminAsync();

        var alpha = await client.GetFromJsonAsync<ArAgingReportDto<ArAgingDetailRowDto>>($"{Detail}?{AsOf}&customerId=10&currencyCode=USD");

        alpha!.Rows.Select(r => (r.DnNo, r.Type, r.Days, r.Amounts.ArAmt, r.Amounts.ClosedAmt, r.Amounts.BalAmt))
            .Should().Equal(("DN0000001", "IV", 34, 500m, 160m, 340m));
        alpha.CurrencyTotals.Single().Amounts.BalAmt.Should().Be(340m);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();
        string[] paths = [Summary, Summary + ArAgingRoutes.PdfSuffix, Detail, Detail + ArAgingRoutes.PdfSuffix];

        foreach (var path in paths)
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Summary)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
