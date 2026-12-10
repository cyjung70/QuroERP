using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/sales-tax and .pdf (TASK-SD-061, SD-UC-049): the screen permission, the rows with their total and the
/// conditions passed on. The rules are covered by SalesTaxReportTests, the PDF by SalesTaxDocumentTests and the SQL on real
/// PostgreSQL by SalesTaxRepositoryTests.
/// </summary>
public class SalesTaxApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Report = "/" + SalesTaxRoutes.Base;
    private const string Period = "fromDt=2026-11-01&toDt=2026-11-30";

    private InMemorySalesTaxRepository Repository => (InMemorySalesTaxRepository)factory.Services.GetRequiredService<ISalesTaxRepository>();

    [Fact, Trait("Id", "SD-UT-982"), Trait("Id", "SD-UC-049-T01"), Trait("Rule", "SD-BR-982")]
    public async Task Report_GivesTheRowsPerStateTaxAreaAndCertificate_WithTheCreditMemoNegative_AndTheTotal()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<SalesTaxReportDto>($"{Report}?{Period}");

        report!.Rows.Should().Equal(
            new SalesTaxRowDto("CA", null, null, null, "R-100", 0m, 400m, 0m),
            new SalesTaxRowDto("CA", 1, "CA-LA", "Los Angeles", null, 80m, 0m, 8m),
            new SalesTaxRowDto("NY", 3, "NY-NYC", "New York City", null, 300m, 0m, 27m));
        report.Total.Should().Be(new SalesTaxTotalDto(380m, 400m, 35m));
        (report.FromDt, report.ToDt, report.BaseCurrencyCode).Should().Be((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "KRW"));
        Repository.LastFilter.Should().Be(new SalesTaxFilter(new(2026, 11, 1), new(2026, 11, 30)));
    }

    [Fact, Trait("Id", "SD-UT-982"), Trait("Id", "SD-UC-049-T03"), Trait("Rule", "SD-BR-982")]
    public async Task TheStateAndTaxAreaConditions_KeepTheirRows()
    {
        var client = await factory.AdminAsync();

        var ny = await client.GetFromJsonAsync<SalesTaxReportDto>($"{Report}?{Period}&stateCode=NY");
        var la = await client.GetFromJsonAsync<SalesTaxReportDto>($"{Report}?{Period}&taxAreaId=1");

        ny!.Rows.Select(r => r.TaxAreaCode).Should().Equal("NY-NYC");
        la!.Rows.Select(r => r.TaxAreaCode).Should().Equal("CA-LA");
        la.Total.Should().Be(new SalesTaxTotalDto(80m, 0m, 8m));
    }

    [Fact, Trait("Id", "SD-UT-982"), Trait("Rule", "SD-BR-982")]
    public async Task WithoutDates_ThePeriodIsThisMonthToToday()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<SalesTaxReportDto>(Report);

        report!.FromDt.Should().Be(new DateOnly(report.ToDt.Year, report.ToDt.Month, 1));
        Repository.LastFilter.Should().Be(new SalesTaxFilter(report.FromDt, report.ToDt));
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Report, "/" + SalesTaxRoutes.Pdf })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Report)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
