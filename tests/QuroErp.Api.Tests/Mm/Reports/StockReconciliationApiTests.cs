using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/reports/stock-reconciliations (TASK-MM-029, MM-UC-019): the screen permission, the default of only differences and
/// the conditions. The rules are covered by StockReconciliationTests, the SQL on real PostgreSQL by StockReconciliationRepositoryTests
/// and the PDF by StockReconciliationDocumentTests.
/// </summary>
public class StockReconciliationApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = StockReconciliationRoutes.Base;

    [Fact, Trait("Id", "MM-UC-019-T02"), Trait("Rule", "MM-BR-605")]
    public async Task Search_ByDefault_ReturnsOnlyTheRowsWithADifference()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<StockReconciliationRowDto>>(Base);

        rows!.Select(r => (r.Kind, r.ItemCd, r.WarehouseCode, r.OnhandQty, r.LedgerQty, r.DiffQty))
            .Should().Equal(("WAREHOUSE", "BOLT", (string?)"MAIN", 7m, 5m, 2m));
    }

    [Fact, Trait("Id", "MM-UC-019-T01"), Trait("Rule", "MM-BR-605")]
    public async Task Search_OfAnItemThatMatches_IsEmpty_AndShowsItsRowsWithoutOnlyDifferences()
    {
        var client = await factory.AdminAsync();

        var differences = await client.GetFromJsonAsync<List<StockReconciliationRowDto>>($"{Base}?itemId=2");
        var all = await client.GetFromJsonAsync<List<StockReconciliationRowDto>>($"{Base}?itemId=2&onlyDifferences=false");
        var main = await client.GetFromJsonAsync<List<StockReconciliationRowDto>>($"{Base}?itemId=2&warehouseId=2&onlyDifferences=false");

        differences.Should().BeEmpty();
        all!.Select(r => $"{r.Kind} {r.WarehouseCode}".TrimEnd()).Should().Equal("WAREHOUSE MAIN", "WAREHOUSE SUB", "ITEM");
        all.Should().OnlyContain(r => r.DiffQty == 0);
        main!.Select(r => $"{r.Kind} {r.WarehouseCode}".TrimEnd()).Should().Equal("WAREHOUSE SUB", "ITEM");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        (await client.GetAsync(Base)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync(Base + StockReconciliationRoutes.PdfSuffix)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient().GetAsync(Base)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
