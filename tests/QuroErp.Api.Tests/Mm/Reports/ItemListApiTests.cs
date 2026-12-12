using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using FluentAssertions;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// GET /api/mm/reports/item-list (TASK-MM-017, TASK-MM-019, MM-UC-009): the screen permission, the conditions, the pages of 100
/// rows, and the PDF and XLSX of every row. The rules are covered by ItemStockListTests and on real PostgreSQL by ItemListRepositoryTests.
/// </summary>
public class ItemListApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Route = ItemListRoutes.Base;

    [Fact, Trait("Id", "MM-UC-009-T01"), Trait("Rule", "MM-BR-651"), Trait("Rule", "MM-BR-652")]
    public async Task Rows_AreTheUsedItems_ByClassThenCode_WithTheirColumns()
    {
        var client = await factory.AdminAsync();

        var page = await client.GetFromJsonAsync<ItemListPageDto>(Route);

        page!.Rows.Select(r => r.ItemCd).Should().Equal("BOLT", "NUT");
        page.Total.Should().Be(2);
        page.Rows[0].Should().Be(new ItemListRowDto(1, "BOLT", "Hex Bolt", "HW", false, 12m, 20m, 3m, 1.5m, 4m, "A-01", "880001", true));
    }

    [Fact, Trait("Id", "MM-UC-009-T01"), Trait("Rule", "MM-BR-651")]
    public async Task StockOption_ValidFlagAll_AndRows_FilterTheItems()
    {
        var client = await factory.AdminAsync();

        var minus = await client.GetFromJsonAsync<ItemListPageDto>($"{Route}?stockOption=Minus");
        var zeroOrMinus = await client.GetFromJsonAsync<ItemListPageDto>($"{Route}?stockOption=MinusZero&validFlag=ALL");
        var first = await client.GetFromJsonAsync<ItemListPageDto>($"{Route}?validFlag=ALL&rows=1&itemCd=b");

        minus!.Rows.Select(r => r.ItemCd).Should().Equal("NUT");
        zeroOrMinus!.Rows.Select(r => r.ItemCd).Should().Equal("PANEL", "NUT");
        first!.Rows.Select(r => r.ItemCd).Should().Equal("BOLT");
    }

    [Fact, Trait("Id", "MM-UT-654"), Trait("Rule", "MM-BR-654")]
    public async Task Page_IsAPageOf100RowsInsideTheMostRows_WithTheRowCount()
    {
        var client = await factory.AdminAsync();

        var second = await client.GetFromJsonAsync<ItemListPageDto>($"{Route}?validFlag=ALL&page=2");
        var limited = await client.GetFromJsonAsync<ItemListPageDto>($"{Route}?validFlag=ALL&rows=2&page=1");

        ItemListRoutes.PageSize.Should().Be(100);
        second!.Rows.Should().BeEmpty();
        second.Total.Should().Be(3);
        limited!.Rows.Select(r => r.ItemCd).Should().Equal("PANEL", "BOLT");
        limited.Total.Should().Be(2);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Route, Route + ItemListRoutes.PdfSuffix, Route + ItemListRoutes.XlsxSuffix })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact, Trait("Id", "MM-UT-653"), Trait("Rule", "MM-BR-653")]
    public async Task Xlsx_HasTheSameConditionsAndRowsAsTheScreen()
    {
        var client = await factory.AdminAsync();

        using var response = await client.GetAsync($"{Route}{ItemListRoutes.XlsxSuffix}?itemClass=HW&warehouseId=1&stockOption=All");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("item-list.xlsx");
        using var workbook = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
        workbook.Worksheets.Single().CellsUsed().Select(c => c.GetString()).Should().Contain(["BOLT", "NUT", "MAIN", "HW", "880001", "A-01", "20"]);
    }
}
