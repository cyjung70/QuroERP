using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/customer-balance and -detail (TASK-SD-044, SD-UC-035, SD-UC-036): the screen permission, the rows and totals
/// and the conditions passed on. The rules are covered by CustomerBalanceReportTests and on real PostgreSQL by
/// CustomerBalanceRepositoryTests.
/// </summary>
public class CustomerBalanceApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Summary = CustomerBalanceRoutes.Summary;
    private const string Detail = CustomerBalanceRoutes.Detail;
    private const string AsOf = "toDt=2026-12-05";

    private InMemoryCustomerBalanceRepository Repository =>
        (InMemoryCustomerBalanceRepository)factory.Services.GetRequiredService<ICustomerBalanceRepository>();

    [Fact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UT-821"), Trait("Id", "SD-UC-035-T01"), Trait("Rule", "SD-BR-821")]
    public async Task Summary_GivesARowPerCurrencyAndCustomerWithABalance_TheCurrencyTotals_AndTheBaseTotal()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<CustomerBalanceReportDto<CustomerBalanceRowDto>>($"{Summary}?{AsOf}");

        // GAMMA FOODS has a 0 balance
        report!.ToDt.Should().Be(new DateOnly(2026, 12, 5));
        report.Rows.Select(r => (r.CurrencyCode, r.CName, r.Amounts.BalAmt)).Should().Equal(
            ("KRW", "ALPHA TRADING", 1_350_000m), ("USD", "ALPHA TRADING", 340m), ("USD", "BETA STORES", 30m));
        report.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.BalAmt)).Should().Equal(("KRW", 1_350_000m), ("USD", 370m));
        report.BaseTotal.BalAmt.Should().Be(1369m);
    }

    [Fact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UC-035-T02"), Trait("Rule", "SD-BR-805")]
    public async Task TheMaxCustomers_LimitTheRows_AndTheConditionsArePassedOn()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<CustomerBalanceReportDto<CustomerBalanceRowDto>>(
            $"{Summary}?{AsOf}&rows=1&cName=alpha&currencyCode=usd&customerIds=20");

        report!.Rows.Select(r => r.CName).Should().Equal("ALPHA TRADING");
        report.CurrencyTotals.Single().Amounts.BalAmt.Should().Be(340m);
        // The name is matched in upper case and the summary ignores customer ids
        Repository.LastFilter.Should().BeEquivalentTo(new CustomerBalanceFilter(new(2026, 12, 5), "ALPHA", "USD", null));
    }

    [Fact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UC-036-T01"), Trait("Rule", "SD-BR-805")]
    public async Task Detail_ReturnsTheDocumentsOfThePickedCustomers_WithTheirAmountsAndRunningBalance()
    {
        var client = await factory.AdminAsync();

        var detail = await client.GetFromJsonAsync<CustomerBalanceReportDto<CustomerBalanceDetailRowDto>>(
            $"{Detail}?{AsOf}&customerIds=10&customerIds=20&currencyCode=USD");

        detail!.Rows.Select(r => (r.DnNo, r.Amounts.TotAmt, r.Amounts.RcptAmt, r.Amounts.DcAmt, r.Amounts.BalAmt, r.CumAmt)).Should().Equal(
            ("DN0000001", 500m, 150m, 10m, 340m, 340m), ("DN0000003", 30m, 0m, 0m, 30m, 30m));
        detail.CurrencyTotals.Single().Amounts.Should().Be(new CustomerBalanceAmountsDto(530m, 150m, 10m, 0m, 370m));
        Repository.LastFilter!.CustomerIds.Should().Equal(10, 20);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();
        string[] paths = [Summary, Summary + CustomerBalanceRoutes.PdfSuffix, Detail, Detail + CustomerBalanceRoutes.PdfSuffix];

        foreach (var path in paths)
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Summary)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
