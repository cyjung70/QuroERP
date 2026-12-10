using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/reports/ap-status (TASK-MM-033, MM-UC-022): the screen permission, the rows and totals, the conditions passed on and
/// the bucket days check (MM-BR-972). The rules are covered by ApStatusReportTests and on real PostgreSQL by ApStatusRepositoryTests.
/// </summary>
public class ApStatusApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Lines = ApStatusRoutes.Lines;
    private const string AsOf = "curDt=2026-12-05";

    private InMemoryApStatusRepository Repository => (InMemoryApStatusRepository)factory.Services.GetRequiredService<IApStatusRepository>();

    [Fact, Trait("Id", "MM-UT-974"), Trait("Id", "MM-UT-981"), Trait("Id", "MM-UC-022-T01"), Trait("Rule", "MM-BR-974")]
    public async Task Lines_GiveTheOpenInvoicesByCurrencyAndAge_TheCurrencyTotals_AndTheBaseTotal()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<ApStatusReportDto>($"{Lines}?{AsOf}");

        report!.Days.Should().Be(30);
        report.CurDt.Should().Be(new DateOnly(2026, 12, 5));
        // the invoice of 70 paid in full on 2026-11-30 is left out
        report.Rows.Select(r => (r.CurrencyCode, r.Bucket, r.Aging, r.VName, r.InvoiceNo, r.RefNo, r.TotAmt, r.BalAmt)).Should().Equal(
            ("KRW", 1, 4, "MAPLE SUPPLY", "VI2611000001", "M-902", 1_350_000m, 1_350_000m),
            ("USD", 0, -15, "OAK PARTS", "VI2611000002", "OAK-17", 30m, 30m),
            ("USD", 2, 34, "MAPLE SUPPLY", "VI2610000001", "M-881", 500m, 340m));
        report.CurrencyTotals.Select(t => (t.CurrencyCode, t.TotAmt, t.BalAmt)).Should().Equal(("KRW", 1_350_000m, 1_350_000m), ("USD", 530m, 370m));
        // the stored base totals of the open documents, the share of each balance, in the company's base currency
        report.BaseTotal.Should().Be(new ApStatusTotalDto(report.BaseCurrencyCode, 1529m, 1369m));
    }

    [Fact, Trait("Id", "MM-UT-971"), Trait("Id", "MM-UC-022-T03"), Trait("Rule", "MM-BR-971")]
    public async Task APaymentAfterTheAsOfDate_IsNotCounted_AndTheAsOfDateIsPassedOn()
    {
        var client = await factory.AdminAsync();

        var before = await client.GetFromJsonAsync<ApStatusReportDto>($"{Lines}?{AsOf}");
        Repository.LastAsOf.Should().Be(new DateOnly(2026, 12, 5));
        var after = await client.GetFromJsonAsync<ApStatusReportDto>($"{Lines}?curDt=2026-12-10");

        before!.Rows.Single(r => r.InvoiceNo == "VI2610000001").BalAmt.Should().Be(340m);
        after!.Rows.Should().NotContain(r => r.InvoiceNo == "VI2610000001");
    }

    [Fact, Trait("Id", "MM-UT-972"), Trait("Rule", "MM-BR-972")]
    public async Task TheBucketDays_MoveTheBuckets()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<ApStatusReportDto>($"{Lines}?{AsOf}&days=10");

        // 34 days past due with N = 10: over 30
        report!.Days.Should().Be(10);
        report.Rows.Single(r => r.InvoiceNo == "VI2610000001").Bucket.Should().Be(4);
    }

    [Theory, Trait("Id", "MM-UT-972"), Trait("Rule", "MM-BR-972")]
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

        foreach (var path in new[] { Lines, Lines + ApStatusRoutes.PdfSuffix })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Lines)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
