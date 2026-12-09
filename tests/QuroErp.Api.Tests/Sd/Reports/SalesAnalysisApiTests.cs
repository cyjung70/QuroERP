using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using R = QuroErp.Contracts.Sd.Reports.SalesAnalysisRoutes;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/sales-by-* (TASK-SD-016, SD-UC-011 to SD-UC-018, SD-UC-022): the screen permission, the rows of each view,
/// the conditions passed on, the required conditions and the XLSX of the same rows (SD-BR-969). The rules are covered by
/// SalesAnalysisReportTests and on real PostgreSQL by SalesAnalysisRepositoryTests.
/// </summary>
public class SalesAnalysisApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Period = "fromDt=2026-11-28&toDt=2026-12-05";

    private InMemorySalesAnalysisRepository Repository =>
        (InMemorySalesAnalysisRepository)factory.Services.GetRequiredService<ISalesAnalysisRepository>();

    [Fact, Trait("Id", "SD-UT-952"), Trait("Rule", "SD-BR-952")]
    public async Task Customer_ReturnsEachCustomerAndDocumentType_WithTheNamePrefixInUpperCase()
    {
        var client = await factory.AdminAsync();

        var all = await client.GetFromJsonAsync<List<SalesByCustomerRowDto>>($"{R.Customer}?{Period}");
        var beta = await client.GetFromJsonAsync<List<SalesByCustomerRowDto>>($"{R.Customer}?{Period}&cName=be");

        all!.Select(r => (r.CName, r.Type, r.Amount, r.Rep))
            .Should().Equal(("ALPHA TRADING", "IV", 100m, "PARK"), ("ALPHA TRADING", "CM", -20m, "PARK"), ("BETA STORES", "IV", 30m, null));
        beta!.Select(r => r.CustomerId).Should().Equal(20L);
        Repository.LastFilter.Should().BeEquivalentTo(new SalesLineFilter(new(2026, 11, 28), new(2026, 12, 5), CNamePrefix: "BE"));
    }

    [Fact, Trait("Id", "SD-UC-011-T02"), Trait("Rule", "SD-BR-952")]
    public async Task WithoutDates_TheCustomerViewIsToday_AndTheDetail120Days()
    {
        var client = await factory.AdminAsync();

        await client.GetFromJsonAsync<List<SalesByCustomerRowDto>>(R.Customer);
        Repository.LastFilter!.From.Should().Be(Repository.LastFilter.To);

        await client.GetFromJsonAsync<List<SalesByCustomerDetailRowDto>>($"{R.CustomerDetail}?customerIds=10");
        Repository.LastFilter!.To.Should().Be(Repository.LastFilter.From.AddDays(120));
    }

    [Fact, Trait("Id", "SD-UT-953"), Trait("Rule", "SD-BR-953")]
    public async Task CustomerDetail_ReturnsTheDocumentsOfTheChosenCustomers_AndNeedsOne()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<SalesByCustomerDetailRowDto>>($"{R.CustomerDetail}?{Period}&customerIds=10&customerIds=20");
        using var none = await client.GetAsync($"{R.CustomerDetail}?{Period}");

        rows!.Select(r => (r.CName, r.DnNo, r.Amount, r.RunningAmt)).Should().Equal(
            ("ALPHA TRADING", "CM0000001", -20m, -20m), ("ALPHA TRADING", "IV0000001", 100m, 80m), ("BETA STORES", "IV0000002", 30m, 30m));
        Repository.LastFilter!.CustomerIds.Should().Equal(10L, 20L);
        none.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact, Trait("Id", "SD-UT-956"), Trait("Rule", "SD-BR-956")]
    public async Task Item_ReturnsEachItemClass_WithTheItemConditions()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<SalesByItemRowDto>>($"{R.Item}?{Period}&itemType=INVENTORY&itemClass=HW&validFlag=y");

        rows!.Should().Equal(new SalesByItemRowDto("HW", 12m, 150m, 9m, 110m, 3m, 40m));
        Repository.LastFilter.Should().BeEquivalentTo(
            new SalesLineFilter(new(2026, 11, 28), new(2026, 12, 5), ItemType: "INVENTORY", ItemClass: "HW", Valid: "Y"));
    }

    [Fact, Trait("Id", "SD-UT-957"), Trait("Rule", "SD-BR-957")]
    public async Task Item2_ReturnsTheItemsOfTheClass_AndNeedsAClass()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<SalesByItem2RowDto>>($"{R.Item2}?{Period}&itemClass=HW&itemCd=bo");
        using var none = await client.GetAsync($"{R.Item2}?{Period}");

        rows!.Select(r => (r.ItemCd, r.Inactive, r.OnhandQty, r.SalesQty, r.SalesAmt))
            .Should().Equal(("BOLT", false, 5m, 8m, 80m), ("NUT", true, 0m, 1m, 30m));
        none.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact, Trait("Id", "SD-UT-958"), Trait("Rule", "SD-BR-958")]
    public async Task ItemCustomer_ReturnsEverySalesLine()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<SalesByItemCustomerRowDto>>($"{R.ItemCustomer}?{Period}");

        rows!.Select(r => (r.ItemCd, r.CName, r.DnNo, r.Qty, r.Amount)).Should().Equal(
            ("BOLT", "ALPHA TRADING", "CM0000001", -2m, -20m), ("BOLT", "ALPHA TRADING", "IV0000001", 10m, 100m),
            ("NUT", "BETA STORES", "IV0000002", 1m, 30m));
    }

    [Fact, Trait("Id", "SD-UT-959"), Trait("Rule", "SD-BR-959")]
    public async Task ItemDetail_ReturnsTheLinesOfTheItem_AndNeedsAnItem()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<SalesByItemDetailRowDto>>($"{R.ItemDetail}?{Period}&itemId=200");
        using var none = await client.GetAsync($"{R.ItemDetail}?{Period}");

        rows!.Should().Equal(new SalesByItemDetailRowDto(31, "HW", "NUT", new(2026, 12, 1), "IV0000002", "BETA STORES", 1m, 30m, "USD", 30m));
        none.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact, Trait("Id", "SD-UT-954"), Trait("Id", "SD-UT-955"), Trait("Rule", "SD-BR-954")]
    public async Task Rep_ReturnsEachRepOfTheInvoice_AndTheDetailHasSubtotals()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<SalesByRepRowDto>>($"{R.Rep}?{Period}");
        var detail = await client.GetFromJsonAsync<List<SalesByRepDetailRowDto>>($"{R.RepDetail}?{Period}");

        rows!.Should().Equal(new SalesByRepRowDto("KIM", 80m), new SalesByRepRowDto(null, 30m));
        detail!.Select(r => (r.Rep, r.DnNo, r.Amount, r.Subtotal)).Should().Equal(
            ("KIM", "CM0000001", -20m, false), ("KIM", "IV0000001", 100m, false), ("KIM", null, 80m, true),
            (null, "IV0000002", 30m, false), (null, null, 30m, true));
    }

    [Fact, Trait("Id", "SD-UT-965"), Trait("Rule", "SD-BR-965")]
    public async Task Class_ReturnsTheMonthsOfTheYear()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<SalesByClassRowDto>>($"{R.Class}?year=2026");

        var hw = rows!.Should().ContainSingle().Subject;
        (hw.ItemClass, hw.TotalSales, hw.TotalCredit, hw.TotalActual).Should().Be(("HW", 130m, 20m, 110m));
        hw.Sales[11].Should().Be(130m);
        hw.Credit[11].Should().Be(20m);
        Repository.LastFilter.Should().BeEquivalentTo(new SalesLineFilter(new(2026, 1, 1), new(2026, 12, 31)));
    }

    [Fact, Trait("Id", "SD-UT-970"), Trait("Rule", "SD-BR-970")]
    public async Task TheSamePeriod_GivesTheSameNetTotal_InEveryView()
    {
        var client = await factory.AdminAsync();

        var customer = await client.GetFromJsonAsync<List<SalesByCustomerRowDto>>($"{R.Customer}?{Period}");
        var rep = await client.GetFromJsonAsync<List<SalesByRepRowDto>>($"{R.Rep}?{Period}");
        var item = await client.GetFromJsonAsync<List<SalesByItemRowDto>>($"{R.Item}?{Period}");

        customer!.Sum(r => r.Amount).Should().Be(110m);
        rep!.Sum(r => r.Amount).Should().Be(110m);
        item!.Sum(r => r.SalesAmt).Should().Be(110m);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var route in R.All)
        {
            foreach (var path in new[] { route, route + R.PdfSuffix, route + R.XlsxSuffix })
            {
                (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
            }
        }
        (await factory.CreateClient().GetAsync(R.Customer)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-969")]
    public async Task Xlsx_HasTheSameRowsAsTheScreen_ForEachView()
    {
        var client = await factory.AdminAsync();

        using var customer = await client.GetAsync($"{R.Customer}{R.XlsxSuffix}?{Period}");
        using var repDetail = await client.GetAsync($"{R.RepDetail}{R.XlsxSuffix}?{Period}");
        using var item2 = await client.GetAsync($"{R.Item2}{R.XlsxSuffix}?{Period}");

        customer.StatusCode.Should().Be(HttpStatusCode.OK);
        customer.Content.Headers.ContentType!.MediaType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        customer.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("sales-by-customer.xlsx");
        repDetail.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("sales-by-rep-detail.xlsx");
        using var customerBook = new XLWorkbook(new MemoryStream(await customer.Content.ReadAsByteArrayAsync()));
        customerBook.Worksheets.Single().CellsUsed().Select(c => c.GetString()).Should().Contain(["ALPHA TRADING", "BETA STORES", "PARK"]);
        using var repBook = new XLWorkbook(new MemoryStream(await repDetail.Content.ReadAsByteArrayAsync()));
        repBook.Worksheets.Single().CellsUsed().Select(c => c.GetString()).Should().Contain(["KIM", "IV0000001", "IV0000002"]);
        // A required condition is checked for the files too
        item2.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
