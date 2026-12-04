using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using FluentAssertions;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/reports/inventory-statement and -detail (TASK-MM-022, MM-UC-014, MM-UC-015): the screen permission, the rows, the
/// item class the detail needs and the XLSX of the same rows. The rules are covered by InventoryStatementTests and on real
/// PostgreSQL by InventoryStatementRepositoryTests.
/// </summary>
public class InventoryStatementApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Summary = InventoryStatementRoutes.Summary;
    private const string Detail = InventoryStatementRoutes.Detail;

    [Fact, Trait("Id", "MM-UC-014-T03"), Trait("Rule", "MM-BR-657")]
    public async Task Summary_ReturnsOneRowPerItemClass()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<InventoryStatementRowDto>>($"{Summary}?curDt=2026-11-20");

        rows!.Select(r => (r.ItemClass, r.ItemId, r.CarryOverQty, r.PurchaseQty, r.SalesQty, r.OnhandQty, r.FobAmt, r.StockAmt, r.SalesAmt))
            .Should().Equal(("HW", (long?)null, 12m, 5m, 3m, 14m, 24m, 31m, 12m));
    }

    [Fact, Trait("Id", "MM-UC-015-T03"), Trait("Rule", "MM-BR-658")]
    public async Task Detail_ReturnsTheItemsOfTheClass_ByCodePrefix()
    {
        var client = await factory.AdminAsync();

        var all = await client.GetFromJsonAsync<List<InventoryStatementRowDto>>($"{Detail}?itemClass=HW");
        var bolts = await client.GetFromJsonAsync<List<InventoryStatementRowDto>>($"{Detail}?itemClass=HW&itemCd=bo");

        all!.Select(r => (r.ItemCd, r.OnhandQty)).Should().Equal(("BOLT", 12m), ("NUT", 2m));
        bolts!.Select(r => r.ItemCd).Should().Equal("BOLT");
    }

    [Fact, Trait("Id", "MM-UC-015-T03"), Trait("Rule", "MM-BR-658")]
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
        string[] paths =
        [
            Summary, Summary + InventoryStatementRoutes.PdfSuffix, Summary + InventoryStatementRoutes.XlsxSuffix,
            $"{Detail}?itemClass=HW", Detail + InventoryStatementRoutes.PdfSuffix, Detail + InventoryStatementRoutes.XlsxSuffix,
        ];

        foreach (var path in paths)
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Summary)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact, Trait("Id", "MM-UC-014-T03"), Trait("Rule", "MM-BR-657")]
    public async Task Xlsx_HasTheSameRowsAsTheScreen()
    {
        var client = await factory.AdminAsync();

        using var response = await client.GetAsync($"{Detail}{InventoryStatementRoutes.XlsxSuffix}?itemClass=HW&warehouseId=1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("inventory-statement-detail.xlsx");
        using var workbook = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
        workbook.Worksheets.Single().CellsUsed().Select(c => c.GetString()).Should().Contain(["BOLT", "NUT", "MAIN", "HW"]);
    }
}
