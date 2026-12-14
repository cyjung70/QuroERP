using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/reports/inventory-aging and -detail (TASK-MM-020, TASK-MM-021, MM-UC-012, MM-UC-013): the screen permission, the
/// rows, the term days, the item class the detail needs and the PDF. The rules are covered by InventoryAgingTests and on real
/// PostgreSQL by InventoryAgingRepositoryTests.
/// </summary>
public class InventoryAgingApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Summary = InventoryAgingRoutes.Summary;
    private const string Detail = InventoryAgingRoutes.Detail;

    [Fact, Trait("Id", "MM-UC-012-T03"), Trait("Rule", "MM-BR-655")]
    public async Task Summary_ReturnsOneRowPerItemClass_InTheTermsOfTheLastDelivery()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<InventoryAgingRowDto>>($"{Summary}?curDt=2026-11-20&terms=15");

        rows!.Select(r => (r.ItemClass, r.ItemId, r.Term1Qty, r.Term5Qty, r.Term6Qty)).Should().Equal(
            ("CB", (long?)null, 0m, 0m, 5m),
            ("HW", (long?)null, 12m, 0m, 2m));
    }

    [Fact, Trait("Id", "MM-UC-012-T02"), Trait("Rule", "MM-BR-655")]
    public async Task Summary_WithTermsOf30_PutsAnOlderDeliveryInAnEarlierTerm()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<InventoryAgingRowDto>>($"{Summary}?curDt=2026-11-20&terms=30");

        // 2026-08-01 to 2026-11-20 is 111 days: 91~120 with N = 30
        rows!.Single(r => r.ItemClass == "CB").Term4Qty.Should().Be(5m);
    }

    [Theory, Trait("Id", "MM-UC-012-T03"), Trait("Rule", "MM-BR-655")]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task TermsLessThanOne_Returns400(int terms)
    {
        var client = await factory.AdminAsync();

        using var response = await client.GetAsync($"{Summary}?terms={terms}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("MM-E-655");
    }

    [Fact, Trait("Id", "MM-UC-013-T03"), Trait("Rule", "MM-BR-656")]
    public async Task Detail_ReturnsTheItemsOfTheClass_ByItemCode()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<InventoryAgingRowDto>>($"{Detail}?curDt=2026-11-20&itemClass=HW");

        rows!.Select(r => (r.ItemCd, r.Term1Qty, r.Term6Qty)).Should().Equal(("BOLT", 12m, 0m), ("NUT", 0m, 2m));
    }

    [Fact, Trait("Id", "MM-UC-013-T03"), Trait("Rule", "MM-BR-656")]
    public async Task Detail_WithoutAnItemClass_Returns400()
    {
        var client = await factory.AdminAsync();

        using var response = await client.GetAsync(Detail);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("Common-E-005");
        problem.GetProperty("args")[0].GetString().Should().Be("itemClass");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();
        string[] paths = [Summary, Summary + InventoryAgingRoutes.PdfSuffix, $"{Detail}?itemClass=HW", Detail + InventoryAgingRoutes.PdfSuffix];

        foreach (var path in paths)
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Summary)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // The PDF itself is covered with real Chromium by InventoryAgingDocumentTests
    [Fact, Trait("Id", "MM-UC-013-T03"), Trait("Rule", "MM-BR-656")]
    public async Task Pdf_ChecksTheConditionsLikeTheRows()
    {
        var client = await factory.AdminAsync();

        using var noClass = await client.GetAsync(Detail + InventoryAgingRoutes.PdfSuffix);
        using var noTerms = await client.GetAsync($"{Summary}{InventoryAgingRoutes.PdfSuffix}?terms=0");

        (await noClass.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-005");
        (await noTerms.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("MM-E-655");
    }
}
