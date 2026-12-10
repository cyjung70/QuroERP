using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/reports/vat-purchase, .csv and /print.pdf (TASK-MM-042, MM-UC-029): the screen permission, the tax kind and vendor
/// rows with their totals, the conditions passed on and the CSV. The rules are covered by VatPurchaseReportTests and on real
/// PostgreSQL by VatPurchaseRepositoryTests.
/// </summary>
public class VatPurchaseApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Report = VatPurchaseRoutes.Base;
    private const string Period = "fromDt=2026-10-01&toDt=2026-12-31";

    private InMemoryVatPurchaseRepository Repository =>
        (InMemoryVatPurchaseRepository)factory.Services.GetRequiredService<IVatPurchaseRepository>();

    [Fact, Trait("Id", "MM-UT-982"), Trait("Id", "MM-UC-029-T01"), Trait("Id", "MM-UC-029-T02"), Trait("Id", "MM-UC-029-T03"),
     Trait("Rule", "MM-BR-982")]
    public async Task Report_GivesTheKinds_WithDeductibleSplit_AndTheDebitMemoNegative_AndTheVendors()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<VatPurchaseReportDto>($"{Report}?{Period}");

        report!.Kinds.Select(k => (k.TaxKind, k.Amounts.SupplyAmt, k.Amounts.TaxAmt, k.Amounts.DeductibleTaxAmt, k.Amounts.NonDeductibleTaxAmt))
            .Should().Equal(
                ("VAT_STANDARD", 120_000m, 12_000m, 8_000m, 4_000m),
                ("VAT_ZERO", 50_000m, 0m, 0m, 0m),
                ("VAT_EXEMPT", 30_000m, 0m, 0m, 0m));
        report.KindTotal.Should().Be(new VatPurchaseAmountsDto(200_000m, 12_000m, 8_000m, 4_000m));
        report.Vendors.Select(v => (v.VName, v.BusinessRegNo, v.InvoiceCount, v.SupplyAmt, v.TaxAmt)).Should().Equal(
            ("ALPHA SUPPLY", "1234567891", 2, 120_000m, 12_000m),
            ("BETA PARTS", "2208123459", 1, 50_000m, 0m));
        report.VendorTotal.Should().Be(new VatPurchaseVendorTotalDto(3, 170_000m, 12_000m));
        (report.FromDt, report.ToDt).Should().Be((new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31)));
    }

    [Fact, Trait("Id", "MM-UT-982"), Trait("Rule", "MM-BR-982")]
    public async Task TheConditions_ArePassedOn_AndAMissingEndTakesTheQuarterOfTheStart()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<VatPurchaseReportDto>($"{Report}?fromDt=2026-04-10&vendorId=20");

        Repository.LastFilter.Should().Be(new VatPurchaseFilter(new(2026, 4, 10), new(2026, 6, 30), 20));
        report!.Vendors.Select(v => v.VName).Should().Equal("BETA PARTS");
    }

    [Fact, Trait("Id", "MM-UT-982"), Trait("Rule", "MM-BR-982")]
    public async Task Csv_GivesTheVendorRows_WithTitlesInTheUsersLanguage()
    {
        var client = await factory.AdminAsync();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ko");

        var response = await client.GetAsync($"{VatPurchaseRoutes.Csv}?{Period}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var bytes = await response.Content.ReadAsByteArrayAsync();
        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Should().Equal(
            "사업장,사업자등록번호,상호,매수,공급가액,세액",
            "HEAD OFFICE,1234567891,ALPHA SUPPLY,2,120000,12000",
            "HEAD OFFICE,2208123459,BETA PARTS,1,50000,0");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Report, VatPurchaseRoutes.Csv, VatPurchaseRoutes.Pdf })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Report)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
