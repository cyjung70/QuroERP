using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/open-balance and .pdf (TASK-SD-050, SD-UC-041): the screen permission, the rows and totals, the conditions
/// passed on and the customer check. The rules are covered by OpenBalanceReportTests and on real PostgreSQL by
/// OpenBalanceRepositoryTests.
/// </summary>
public class OpenBalanceApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Report = OpenBalanceRoutes.Report;

    private InMemoryOpenBalanceRepository Repository =>
        (InMemoryOpenBalanceRepository)factory.Services.GetRequiredService<IOpenBalanceRepository>();

    [Fact, Trait("Id", "SD-UT-809"), Trait("Id", "SD-UT-821"), Trait("Id", "SD-UC-041-T02"), Trait("Rule", "SD-BR-809")]
    public async Task Report_GivesTheDocumentsByCurrencyAndDate_TheCurrencyTotals_AndTheBaseTotal()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<OpenBalanceReportDto>($"{Report}?customerId=10");

        report!.CName.Should().Be("ALPHA TRADING");
        report.Rows.Select(r => (r.CurrencyCode, r.DnNo, r.Type, r.Amounts.PayAmt, r.Amounts.DcAmt, r.Amounts.BalAmt)).Should().Equal(
            ("KRW", "DN0000003", "IV", 0m, 0m, 1_350_000m),
            ("USD", "DN0000001", "IV", 150m, 10m, 340m),
            ("USD", "CM2611000001", "CM", 0m, 0m, -20m));
        report.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.BalAmt)).Should().Equal(("KRW", 1_350_000m), ("USD", 320m));
        report.BaseTotal.BalAmt.Should().Be(1319m);
        Repository.LastFilter.Should().Be(new OpenBalanceFilter(10, null));
    }

    [Fact, Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public async Task TheCurrency_IsPassedOnInUpperCase()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<OpenBalanceReportDto>($"{Report}?customerId=10&currencyCode=usd");

        report!.Rows.Select(r => r.CurrencyCode).Should().OnlyContain(c => c == "USD").And.HaveCount(2);
        Repository.LastFilter.Should().Be(new OpenBalanceFilter(10, "USD"));
    }

    [Fact, Trait("Id", "SD-UT-809"), Trait("Rule", "SD-BR-809")]
    public async Task ACustomerWithoutOpenDocuments_GivesNoRows()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<OpenBalanceReportDto>($"{Report}?customerId=20");

        report!.CName.Should().Be("BETA STORES");
        report.Rows.Should().BeEmpty();
        report.CurrencyTotals.Should().BeEmpty();
    }

    [Theory, Trait("Id", "SD-UT-809")]
    [InlineData(Report), InlineData(Report + OpenBalanceRoutes.PdfSuffix)]
    public async Task WithoutACustomer_Returns400_CommonE005(string path)
    {
        var client = await factory.AdminAsync();

        var response = await client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-005");
    }

    [Fact, Trait("Id", "SD-UT-809")]
    public async Task AnUnknownCustomer_Returns404_CommonE006()
    {
        var client = await factory.AdminAsync();

        var response = await client.GetAsync($"{Report}?customerId=999");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-006");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();
        string[] paths = [Report + "?customerId=10", Report + OpenBalanceRoutes.PdfSuffix + "?customerId=10"];

        foreach (var path in paths)
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Report)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
