using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/reports/vendor-transactions (TASK-MM-039, MM-UC-027): the screen permission, the rows latest first, the conditions
/// passed on and the vendor checks. The rules are covered by VendorTransactionReportTests and on real PostgreSQL by
/// VendorTransactionRepositoryTests.
/// </summary>
public class VendorTransactionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Route = VendorTransactionRoutes.Base;

    private InMemoryVendorTransactionRepository Repository =>
        (InMemoryVendorTransactionRepository)factory.Services.GetRequiredService<IVendorTransactionRepository>();

    [Fact, Trait("Id", "MM-UT-976"), Trait("Id", "MM-UC-027-T01"), Trait("Rule", "MM-BR-976")]
    public async Task Get_GivesTheFiveTypes_LatestFirst_TheDebitMemoNegative()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<VendorTransactionReportDto>($"{Route}?vendorId=10&from=2026-11-01&to=2026-11-30");

        report!.VName.Should().Be("ACME SUPPLY");
        report.Rows.Select(r => (r.TransDt, r.TransNo, r.TransType, r.Amount)).Should().Equal(
            (new DateOnly(2026, 11, 30), "CP2611000001", "PY", 900m),
            (new DateOnly(2026, 11, 20), "VI2611000002", "VR", -100m),
            (new DateOnly(2026, 11, 5), "GR2611000001", "GR", 1000m),
            (new DateOnly(2026, 11, 5), "VI2611000001", "SI", 1000m),
            (new DateOnly(2026, 11, 2), "PO2611000001", "PO", 1000m));
        Repository.LastFilter.Should().Be(new VendorTransactionFilter(10, new(2026, 11, 1), new(2026, 11, 30)));
    }

    [Fact, Trait("Id", "MM-UT-976"), Trait("Id", "MM-UC-027-T02"), Trait("Rule", "MM-BR-976")]
    public async Task ThePeriodBoundaries_AreIncluded()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<VendorTransactionReportDto>($"{Route}?vendorId=10&from=2026-11-05&to=2026-11-20");

        report!.From.Should().Be(new DateOnly(2026, 11, 5));
        report.To.Should().Be(new DateOnly(2026, 11, 20));
        report.Rows.Select(r => r.TransNo).Should().Equal("VI2611000002", "GR2611000001", "VI2611000001");
    }

    [Fact, Trait("Id", "MM-UT-976"), Trait("Rule", "MM-BR-976")]
    public async Task WithoutDates_ThePeriodIsThe120DaysUpToTheEnd()
    {
        var client = await factory.AdminAsync();

        var report = await client.GetFromJsonAsync<VendorTransactionReportDto>($"{Route}?vendorId=20&to=2026-12-31");

        report!.From.Should().Be(new DateOnly(2026, 9, 2));
        report.Rows.Select(r => r.TransNo).Should().Equal("PO2611000002");
    }

    [Fact, Trait("Id", "MM-UT-976")]
    public async Task WithoutAVendor_Returns400_CommonE005_AndAnUnknownVendor_404_CommonE006()
    {
        var client = await factory.AdminAsync();

        var missing = await client.GetAsync(Route);
        var unknown = await client.GetAsync($"{Route}?vendorId=999");

        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await missing.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-005");
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await unknown.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-006");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Route + "?vendorId=10", Route + VendorTransactionRoutes.PdfSuffix + "?vendorId=10" })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
