using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/ar-status (TASK-SD-043, SD-UC-034): the screen permission, the rows and totals, the conditions passed on and
/// the bucket days check (SD-BR-802). It reads the AR aging documents (InMemoryArAgingRepository). The rules are covered by
/// ArStatusReportTests and the SQL on real PostgreSQL by ArAgingRepositoryTests.
/// </summary>
public class ArStatusApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Lines = ArStatusRoutes.Lines;
    private const string AsOf = "curDt=2026-12-05";

    private InMemoryArAgingRepository Repository => (InMemoryArAgingRepository)factory.Services.GetRequiredService<IArAgingRepository>();

    [Fact, Trait("Id", "SD-UT-804"), Trait("Id", "SD-UT-821"), Trait("Id", "SD-UC-034-T01"), Trait("Rule", "SD-BR-804")]
    public async Task Lines_GiveTheOpenDocumentsByCurrencyBucketAndAge_TheCurrencyTotals_AndTheBaseTotal()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<ArStatusReportDto>($"{Lines}?{AsOf}");

        report!.Days.Should().Be(30);
        report.CurDt.Should().Be(new DateOnly(2026, 12, 5));
        report.Rows.Select(r => (r.CurrencyCode, r.Bucket, r.Aging, r.CName, r.DnNo, r.TotAmt, r.BalAmt)).Should().Equal(
            ("KRW", 1, 4, "ALPHA TRADING", "DN0000002", 1_350_000m, 1_350_000m),
            ("USD", 0, -15, "BETA STORES", "DN0000003", 30m, 30m),
            ("USD", 2, 34, "ALPHA TRADING", "DN0000001", 500m, 340m));
        report.CurrencyTotals.Select(t => (t.CurrencyCode, t.TotAmt, t.BalAmt)).Should().Equal(("KRW", 1_350_000m, 1_350_000m), ("USD", 530m, 370m));
        // the stored base totals of the open documents, the share of each balance, in the company's base currency
        report.BaseTotal.Should().Be(new ArStatusTotalDto(report.BaseCurrencyCode, 1529m, 1369m));
    }

    [Fact, Trait("Id", "SD-UT-801"), Trait("Rule", "SD-BR-801")]
    public async Task AReceiptAfterTheAsOfDate_IsNotCounted_AndTheAsOfDateIsPassedOn()
    {
        var client = await factory.AdminAsync();

        var before = await client.GetFromJsonAsync<ArStatusReportDto>($"{Lines}?curDt=2026-11-19");
        Repository.LastFilter.Should().Be(new ArAgingFilter(new(2026, 11, 19), null, null));
        var after = await client.GetFromJsonAsync<ArStatusReportDto>($"{Lines}?curDt=2026-11-20");

        before!.Rows.Single(r => r.DnNo == "DN0000001").BalAmt.Should().Be(500m);
        after!.Rows.Single(r => r.DnNo == "DN0000001").BalAmt.Should().Be(340m);
    }

    [Fact, Trait("Id", "SD-UT-802"), Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-802"), Trait("Rule", "SD-BR-821")]
    public async Task TheBucketDaysAndTheCurrency_AreUsed()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<ArStatusReportDto>($"{Lines}?{AsOf}&days=10&currencyCode=usd");

        // 34 days past due with N = 10: over 30
        report!.Days.Should().Be(10);
        report.Rows.Select(r => (r.DnNo, r.Bucket)).Should().Equal(("DN0000003", 0), ("DN0000001", 4));
        report.CurrencyTotals.Select(t => t.CurrencyCode).Should().Equal("USD");
        Repository.LastFilter.Should().Be(new ArAgingFilter(new(2026, 12, 5), "USD", null));
    }

    [Theory, Trait("Id", "SD-UT-802"), Trait("Rule", "SD-BR-802")]
    [InlineData(Lines + "?days=0"), InlineData(Lines + "?days=366"), InlineData(Lines + ".pdf?days=0")]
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

        foreach (var path in new[] { Lines, Lines + ArStatusRoutes.PdfSuffix })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Lines)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
