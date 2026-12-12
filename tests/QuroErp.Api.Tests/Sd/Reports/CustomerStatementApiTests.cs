using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/customer-statement and -detail (TASK-SD-047, SD-UC-038, SD-UC-039): the screen permission, the rows and
/// totals and the conditions passed on. The rules are covered by CustomerStatementReportTests and on real PostgreSQL by
/// CustomerStatementRepositoryTests.
/// </summary>
public class CustomerStatementApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Summary = CustomerStatementRoutes.Summary;
    private const string Detail = CustomerStatementRoutes.Detail;
    private const string Period = "fromDt=2026-11-01&toDt=2026-12-05";

    private InMemoryCustomerStatementRepository Repository =>
        (InMemoryCustomerStatementRepository)factory.Services.GetRequiredService<ICustomerStatementRepository>();

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public async Task Summary_GivesARowPerCurrencyAndCustomerWithABalance_TheCurrencyTotals_AndTheBaseTotal()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<CustomerStatementReportDto>($"{Summary}?{Period}");

        // GAMMA FOODS has a 0 balance
        report!.FromDt.Should().Be(new DateOnly(2026, 11, 1));
        report.ToDt.Should().Be(new DateOnly(2026, 12, 5));
        report.Rows.Select(r => (r.CurrencyCode, r.CName, r.BalAmt)).Should().Equal(
            ("KRW", "ALPHA TRADING", 1_350_000m), ("USD", "ALPHA TRADING", 340m), ("USD", "BETA STORES", 30m));
        report.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.ClosingAmt)).Should().Equal(("KRW", 1_350_000m), ("USD", 370m));
        report.BaseTotal.ClosingAmt.Should().Be(1369m);
    }

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UC-038-T01"), Trait("Rule", "SD-BR-807")]
    public async Task TheMaxCustomers_CountCustomers_AndTheConditionsArePassedOn()
    {
        var client = await factory.AdminAsync();

        var one = await client.GetFromJsonAsync<CustomerStatementReportDto>($"{Summary}?{Period}&rows=1&customerIds=20");

        // ALPHA TRADING keeps both currency rows
        one!.Rows.Select(r => (r.CurrencyCode, r.CName)).Should().Equal(("KRW", "ALPHA TRADING"), ("USD", "ALPHA TRADING"));
        Repository.LastFilter.Should().BeEquivalentTo(new CustomerStatementFilter(new(2026, 12, 5), null, null, null),
            "the list ignores customer ids");

        var usd = await client.GetFromJsonAsync<CustomerStatementReportDto>($"{Summary}?{Period}&cName=alpha&currencyCode=usd");

        usd!.Rows.Select(r => r.BalAmt).Should().Equal(340m);
        Repository.LastFilter.Should().BeEquivalentTo(new CustomerStatementFilter(new(2026, 12, 5), "ALPHA", "USD", null));
    }

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UC-039-T01"), Trait("Rule", "SD-BR-807")]
    public async Task Detail_ReturnsTheStatementOfThePickedCustomers_FromTheOpeningToTheClosingBalance()
    {
        var client = await factory.AdminAsync();

        var detail = await client.GetFromJsonAsync<CustomerStatementDetailDto>($"{Detail}?{Period}&customerIds=10&customerIds=20&currencyCode=USD");

        detail!.Statements.Select(s => (s.CName, s.Amounts.OpeningAmt, s.Amounts.ClosingAmt)).Should().Equal(
            ("ALPHA TRADING", 500m, 340m), ("BETA STORES", 0m, 30m));
        detail.Statements[0].Lines.Should().ContainSingle().Which.Should().Be(new CustomerStatementLineDto(
            "RC", new(2026, 11, 20), "RC0000001", "DN0000001", null, 0m, null, 150m, 10m, 0m, 160m, 340m, "CHECK", "1001"));
        detail.CurrencyTotals.Single().Amounts.Should().Be(new CustomerStatementAmountsDto(500m, 30m, 150m, 10m, 0m, 160m, 370m));
        Repository.LastFilter!.CustomerIds.Should().Equal(10, 20);
    }

    [Fact, Trait("Id", "SD-UT-807")]
    public async Task WithoutAPeriod_TheStatementsAreTheLast120DaysToToday()
    {
        var client = await factory.AdminAsync();

        var detail = await client.GetFromJsonAsync<CustomerStatementDetailDto>(Detail);

        (detail!.ToDt.DayNumber - detail.FromDt.DayNumber).Should().Be(120);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();
        string[] paths = [Summary, Summary + CustomerStatementRoutes.PdfSuffix, Detail, Detail + CustomerStatementRoutes.PdfSuffix];

        foreach (var path in paths)
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Summary)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
