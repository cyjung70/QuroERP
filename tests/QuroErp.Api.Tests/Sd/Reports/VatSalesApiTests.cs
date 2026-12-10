using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/vat-sales, /tax-invoices.csv and /print.pdf (TASK-SD-062, SD-UC-050): the screen permission, the tax kind
/// rows split into businesses and individuals, the business customer rows with their totals, the conditions passed on and the tax
/// invoice CSV. The rules are covered by VatSalesReportTests and on real PostgreSQL by VatSalesRepositoryTests.
/// </summary>
public class VatSalesApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Report = VatSalesRoutes.Base;
    private const string Period = "fromDt=2026-10-01&toDt=2026-12-31";

    private InMemoryVatSalesRepository Repository =>
        (InMemoryVatSalesRepository)factory.Services.GetRequiredService<IVatSalesRepository>();

    [Fact, Trait("Id", "SD-UT-983"), Trait("Id", "SD-UC-050-T01"), Trait("Id", "SD-UC-050-T02"), Trait("Id", "SD-UC-050-T04"),
     Trait("Rule", "SD-BR-983")]
    public async Task Report_GivesTheKinds_SplitByParty_TheCreditMemoNegative_AndTheBusinessCustomers()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<VatSalesReportDto>($"{Report}?{Period}");

        report!.Kinds.Select(k => (k.TaxKind, k.Amounts)).Should().Equal(
            ("VAT_STANDARD", new VatSalesAmountsDto(170_000m, 17_000m, 130_000m, 13_000m, 40_000m, 4_000m)),
            ("VAT_ZERO", new VatSalesAmountsDto(80_000m, 0m, 80_000m, 0m, 0m, 0m)),
            ("VAT_EXEMPT", new VatSalesAmountsDto(30_000m, 0m, 30_000m, 0m, 0m, 0m)));
        report.KindTotal.Should().Be(new VatSalesAmountsDto(280_000m, 17_000m, 240_000m, 13_000m, 40_000m, 4_000m));
        report.Customers.Select(c => (c.CName, c.BusinessRegNo, c.InvoiceCount, c.SupplyAmt, c.TaxAmt)).Should().Equal(
            ("ALPHA TRADING", "1234567891", 2, 130_000m, 13_000m),
            ("BETA EXPORT", "2208123459", 1, 80_000m, 0m));
        report.CustomerTotal.Should().Be(new VatSalesCustomerTotalDto(3, 210_000m, 13_000m));
        (report.FromDt, report.ToDt).Should().Be((new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31)));
    }

    [Fact, Trait("Id", "SD-UT-983"), Trait("Rule", "SD-BR-983")]
    public async Task TheConditions_ArePassedOn_AndAMissingEndTakesTheQuarterOfTheStart()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<VatSalesReportDto>($"{Report}?fromDt=2026-04-10&customerId=20");

        Repository.LastFilter.Should().Be(new VatSalesFilter(new(2026, 4, 10), new(2026, 6, 30), 20));
        report!.Customers.Select(c => c.CName).Should().Equal("BETA EXPORT");
    }

    [Fact, Trait("Id", "SD-UT-984"), Trait("Id", "SD-UC-050-T03"), Trait("Id", "SD-UC-050-T04"), Trait("Rule", "SD-BR-984")]
    public async Task Csv_GivesARowPerBusinessTaxInvoice_WithTitlesInTheUsersLanguage()
    {
        var client = await factory.AdminAsync();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ko");

        var response = await client.GetAsync($"{VatSalesRoutes.Csv}?{Period}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var bytes = await response.Content.ReadAsByteArrayAsync();
        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Should().Equal(
            "작성일자,송장 번호,사업자등록번호,상호,대표자,공급가액,세액,품목",
            "2026-10-05,IV0001,1234567891,ALPHA TRADING,KIM,150000,15000,WIDGET A 외 1건",
            "2026-10-20,CM0002,1234567891,ALPHA TRADING,KIM,-20000,-2000,WIDGET A",
            "2026-11-02,IV0003,2208123459,BETA EXPORT,LEE,80000,0,PUMP");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Report, VatSalesRoutes.Csv, VatSalesRoutes.Pdf })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Report)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
