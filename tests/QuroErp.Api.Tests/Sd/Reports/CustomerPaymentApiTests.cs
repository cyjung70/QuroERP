using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/customer-payment (TASK-SD-046, SD-UC-037): the screen permission, the rows by customer and receipt number,
/// the currency totals and the conditions passed on (SD-BR-806). The rules are covered by CustomerPaymentReportTests and on real
/// PostgreSQL by CustomerPaymentRepositoryTests.
/// </summary>
public class CustomerPaymentApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Lines = CustomerPaymentRoutes.Lines;
    private const string November = "fromDt=2026-11-01&toDt=2026-11-30";

    private InMemoryCustomerPaymentRepository Repository =>
        (InMemoryCustomerPaymentRepository)factory.Services.GetRequiredService<ICustomerPaymentRepository>();

    [Fact, Trait("Id", "SD-UT-806"), Trait("Id", "SD-UC-037-T01"), Trait("Id", "SD-UC-037-T03"), Trait("Rule", "SD-BR-806")]
    public async Task Lines_GiveTheReceiptsOfThePeriodByCustomerAndNumber_WithBothEndsIncluded_AndATotalPerCurrency()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<CustomerPaymentReportDto>($"{Lines}?{November}");

        report!.FromDt.Should().Be(new DateOnly(2026, 11, 1));
        report.ToDt.Should().Be(new DateOnly(2026, 11, 30));
        // the receipts on 2026-11-01 and 2026-11-30 are in; the one on 2026-12-01 is not
        report.Rows.Select(r => (r.CName, r.ClsArNo, r.PayMethod, r.RefNo, r.CurrencyCode, r.TotalAmt)).Should().Equal(
            ("ACME", "CR2611000002", "CASH", null, "USD", 40m),
            ("ACME", "CR2611000003", "CHECK", "1001", "USD", 125.5m),
            ("BLUE MART", "CR2611000001", "WIRE", "W-77", "KRW", 500_000m));
        report.CurrencyTotals.Should().Equal(new CustomerPaymentTotalDto("KRW", 500_000m), new CustomerPaymentTotalDto("USD", 165.5m));
    }

    [Fact, Trait("Id", "SD-UT-806"), Trait("Id", "SD-UC-037-T02"), Trait("Rule", "SD-BR-806")]
    public async Task TheCustomerName_IsPassedOnAsAnUpperCaseStart()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<CustomerPaymentReportDto>($"{Lines}?{November}&cName=%20blue%20");

        Repository.LastFilter.Should().Be(new CustomerPaymentFilter(new(2026, 11, 1), new(2026, 11, 30), "BLUE"));
        report!.Rows.Should().ContainSingle().Which.CName.Should().Be("BLUE MART");
        report.CurrencyTotals.Should().Equal(new CustomerPaymentTotalDto("KRW", 500_000m));
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Lines, Lines + CustomerPaymentRoutes.PdfSuffix })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Lines)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
