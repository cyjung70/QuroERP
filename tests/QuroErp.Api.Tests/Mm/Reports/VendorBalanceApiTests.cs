using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/reports/vendor-balance and -detail (TASK-MM-024, MM-UC-016, MM-UC-023): the screen permission, the rows and totals
/// and the conditions passed on. The rules are covered by VendorBalanceReportTests and on real PostgreSQL by
/// VendorBalanceRepositoryTests.
/// </summary>
public class VendorBalanceApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Summary = VendorBalanceRoutes.Summary;
    private const string Detail = VendorBalanceRoutes.Detail;
    private const string Period = "fromDt=2026-10-01&toDt=2026-12-05";

    private InMemoryVendorBalanceRepository Repository =>
        (InMemoryVendorBalanceRepository)factory.Services.GetRequiredService<IVendorBalanceRepository>();

    [Fact, Trait("Id", "MM-UT-978"), Trait("Id", "MM-UT-981"), Trait("Rule", "MM-BR-978"), Trait("Rule", "MM-BR-981")]
    public async Task Summary_GivesARowPerCurrencyAndVendor_TheCurrencyTotals_AndTheBaseTotal()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<VendorBalanceReportDto<VendorBalanceRowDto>>($"{Summary}?{Period}");

        report!.Rows.Select(r => (r.CurrencyCode, r.VName, r.BalAmt)).Should().Equal(
            ("KRW", "ACME PARTS", 1_350_000m),
            ("USD", "ACME PARTS", 320m),
            ("USD", "BOLT WORKS", 30m));
        report.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.BalAmt)).Should().Equal(("KRW", 1_350_000m), ("USD", 350m));
        report.BaseTotal.BalAmt.Should().Be(1349m);
    }

    [Fact, Trait("Id", "MM-UT-978"), Trait("Id", "MM-UC-016-T02"), Trait("Rule", "MM-BR-978")]
    public async Task WithoutConditions_ThePeriodIsTheLast120Days_AndTheConditionsArePassedOn()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<VendorBalanceReportDto<VendorBalanceRowDto>>(Summary);
        (report!.ToDt.DayNumber - report.FromDt.DayNumber).Should().Be(120);

        await client.GetFromJsonAsync<VendorBalanceReportDto<VendorBalanceRowDto>>(
            $"{Summary}?{Period}&vName=%20acme&currencyCode=usd&vendorIds=20");

        // The summary ignores the vendor ids
        Repository.LastFilter.Should().BeEquivalentTo(new VendorBalanceFilter(new(2026, 10, 1), new(2026, 12, 5), "ACME", "USD", null));
    }

    [Fact, Trait("Id", "MM-UT-975"), Trait("Id", "MM-UC-023-T01"), Trait("Id", "MM-UC-023-T04"), Trait("Rule", "MM-BR-975")]
    public async Task Detail_OfSeveralVendors_ShowsTheirInvoicesWithTheRunningBalance_ADebitMemoNegative()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<VendorBalanceReportDto<VendorBalanceDetailRowDto>>(
            $"{Detail}?{Period}&currencyCode=USD&vendorIds=20&vendorIds=10");

        report!.Rows.Select(r => (r.VName, r.InvoiceNo, r.Type, r.Amounts.TotAmt, r.Amounts.ClsAmt, r.Amounts.BalAmt, r.RunAmt)).Should().Equal(
            ("ACME PARTS", "VI2611000001", "INV", 500m, 160m, 340m, 340m),
            ("ACME PARTS", "VI2611000004", "DM", -20m, 0m, -20m, 320m),
            ("BOLT WORKS", "VI2612000001", "INV", 30m, 0m, 30m, 30m));
        report.CurrencyTotals.Single().Amounts.Should().Be(new VendorBalanceAmountsDto(510m, 160m, 350m));
        Repository.LastFilter!.VendorIds.Should().Equal(10, 20);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();
        string[] paths = [Summary, Summary + VendorBalanceRoutes.PdfSuffix, Detail, Detail + VendorBalanceRoutes.PdfSuffix];

        foreach (var path in paths)
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Summary)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
