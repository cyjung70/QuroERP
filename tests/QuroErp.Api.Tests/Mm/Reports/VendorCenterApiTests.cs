using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/reports/vendor-center (TASK-MM-038, MM-UC-026): the screen permission, the rows and the conditions passed on. The
/// rules are covered by VendorCenterReportTests and on real PostgreSQL by VendorCenterRepositoryTests.
/// </summary>
public class VendorCenterApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Route = VendorCenterRoutes.Base;

    private InMemoryVendorCenterRepository Repository =>
        (InMemoryVendorCenterRepository)factory.Services.GetRequiredService<IVendorCenterRepository>();

    [Fact, Trait("Id", "MM-UT-977"), Trait("Id", "MM-UC-026-T01"), Trait("Rule", "MM-BR-977")]
    public async Task Rows_GiveEachVendorByName_WithTheSumOfItsBalances_AndNothingDueAs0()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<VendorCenterRowDto>>(Route);

        rows!.Select(r => (r.VendorId, r.VName, r.CurrencyCode, r.AmtDue)).Should().Equal(
            (1L, "ALPHA SUPPLY", "USD", 460m), (2L, "BETA PARTS", "USD", 0m), (3L, "OLD MILL", "USD", 75m));
    }

    [Theory, Trait("Id", "MM-UC-026-T02"), Trait("Rule", "MM-BR-977")]
    [InlineData("y", "Y", new[] { "ALPHA SUPPLY", "BETA PARTS" })]
    [InlineData("N", "N", new[] { "OLD MILL" })]
    [InlineData("ALL", null, new[] { "ALPHA SUPPLY", "BETA PARTS", "OLD MILL" })]
    public async Task TheUseFlag_LimitsTheVendors(string validFlag, string? valid, string[] names)
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<VendorCenterRowDto>>($"{Route}?validFlag={validFlag}");

        rows!.Select(r => r.VName).Should().Equal(names);
        Repository.LastFilter.Should().Be(new VendorCenterFilter(null, valid));
    }

    [Fact, Trait("Id", "MM-UC-026-T03"), Trait("Rule", "MM-BR-977")]
    public async Task TheStartOfTheName_InAnyCase_LimitsTheVendors()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<VendorCenterRowDto>>($"{Route}?vendorName=%20alp");

        rows!.Select(r => r.VName).Should().Equal("ALPHA SUPPLY");
        Repository.LastFilter.Should().Be(new VendorCenterFilter("ALP", null));
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Route, Route + VendorCenterRoutes.PdfSuffix })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
