using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/customer-transactions (TASK-SD-049, SD-UC-040): the screen permission, the rows by date, the conditions
/// passed on and the customer checks. The rules are covered by CustomerTransactionReportTests and on real PostgreSQL by
/// CustomerTransactionRepositoryTests.
/// </summary>
public class CustomerTransactionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Route = CustomerTransactionRoutes.Base;

    private InMemoryCustomerTransactionRepository Repository =>
        (InMemoryCustomerTransactionRepository)factory.Services.GetRequiredService<ICustomerTransactionRepository>();

    [Fact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T01"), Trait("Rule", "SD-BR-808")]
    public async Task Get_GivesTheFourTypes_ByDate_AVoidInvoiceZero_TheCreditMemoNegative()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<CustomerTransactionReportDto>($"{Route}?customerId=10&from=2026-11-01&to=2026-11-30");

        report!.CName.Should().Be("ACME");
        report.Rows.Select(r => (r.TransDt, r.TransNo, r.TransType, r.SoAmt, r.InvoiceAmt, r.PaymentAmt, r.BalAmt)).Should().Equal(
            (new DateOnly(2026, 11, 2), "SO2611000001", "SO", 1000m, null, null, null),
            (new DateOnly(2026, 11, 5), "DN000001", "IV", null, 1000m, null, 640m),
            (new DateOnly(2026, 11, 6), "DN000002", "IV", null, 0m, null, 0m),
            (new DateOnly(2026, 11, 20), "DN000003", "CM", null, -100m, null, -40m),
            (new DateOnly(2026, 11, 30), "CR2611000001", "CR", null, null, 300m, null));
        Repository.LastFilter.Should().Be(new CustomerTransactionFilter(10, new(2026, 11, 1), new(2026, 11, 30)));
    }

    [Fact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T02"), Trait("Rule", "SD-BR-808")]
    public async Task AReceiptRow_HasTheAppliedCredit_AndTheDiscount()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<CustomerTransactionReportDto>($"{Route}?customerId=10&from=2026-11-01&to=2026-11-30");

        var receipt = report!.Rows.Single(r => r.TransType == "CR");
        receipt.ApplyCreditAmt.Should().Be(60m);
        receipt.DcAmt.Should().Be(20m);
        report.Rows.Where(r => r.TransType != "CR").Should().OnlyContain(r => r.ApplyCreditAmt == null && r.DcAmt == null);
    }

    [Fact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T03"), Trait("Rule", "SD-BR-808")]
    public async Task ThePeriodBoundaries_AreIncluded()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<CustomerTransactionReportDto>($"{Route}?customerId=10&from=2026-11-05&to=2026-11-20");

        report!.From.Should().Be(new DateOnly(2026, 11, 5));
        report.To.Should().Be(new DateOnly(2026, 11, 20));
        report.Rows.Select(r => r.TransNo).Should().Equal("DN000001", "DN000002", "DN000003");
    }

    [Fact, Trait("Id", "SD-UT-808"), Trait("Rule", "SD-BR-808")]
    public async Task WithoutDates_ThePeriodIsThe120DaysUpToTheEnd()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<CustomerTransactionReportDto>($"{Route}?customerId=20&to=2026-12-31");

        report!.From.Should().Be(new DateOnly(2026, 9, 2));
        report.Rows.Select(r => r.TransNo).Should().Equal("SO2611000002");
    }

    [Fact, Trait("Id", "SD-UT-808")]
    public async Task WithoutACustomer_Returns400_CommonE005_AndAnUnknownCustomer_404_CommonE006()
    {
        var client = await factory.AdminAsync();

        var missing = await client.GetAsync(Route);
        var unknown = await client.GetAsync($"{Route}?customerId=999");

        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await missing.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-005");
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await unknown.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-006");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Route + "?customerId=10", Route + CustomerTransactionRoutes.PdfSuffix + "?customerId=10" })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
