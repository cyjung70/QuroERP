using System.Globalization;
using ClosedXML.Excel;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The monthly average sales report (SD-UC-023, SD-UC-024) as PDF with real Chromium and as XLSX: the screen's rows and a total
/// (SD-BR-967, SD-BR-968, SD-BR-969).
/// </summary>
public class MonthlyAverageSalesDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly MonthlyAverageSalesRowDto[] Rows =
    [
        new("FR", null, null, null, 1m, 5m, 0.5m, 2.5m, 1m, 5m, 1m, 5m, 1m, 5m, 1m, 5m, 1m, 5m),
        new("HW", null, null, null, 12m, 1106.25m, 6m, 553.13m, 2m, 20m, 3m, 30m, 4m, 40m, 5m, 50m, 12m, 1106.25m),
    ];

    private static readonly MonthlyAverageSalesRowDto[] DetailRows =
    [
        new("HW", 1, "BOLT", "Hex Bolt", 10m, 100m, 5m, 50m, 2m, 20m, 3m, 30m, 4m, 40m, 5m, 50m, 10m, 100m),
        new("HW", 2, "NUT", "Nut", 2m, 1006.25m, 1m, 503.13m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 2m, 1006.25m),
    ];

    private static readonly MonthlyAverageSalesPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null), false,
        [new MonthlyAverageSalesCondition("Print.MonthlyAverageSales.CurDt", "12/1/2026")], Rows, 2, 2);

    private MonthlyAverageSalesDocument Document => new(fixture.Renderer, new ExcelWriter());

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-967")]
    public void Excel_HasOneRowPerClass_WithEveryColumn_AndATotal()
    {
        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Print, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("Monthly Average Sales");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Item Class");
        Enumerable.Range(1, 15).Select(i => header.Cell(i).GetString()).Should().Equal(
            "Item Class", "This Year Qty", "This Year Amount", "Monthly Avg Qty", "Monthly Avg Amount", "2W Qty", "2W Amount", "1M Qty",
            "1M Amount", "2M Qty", "2M Amount", "3M Qty", "3M Amount", "1Y Qty", "1Y Amount");
        sheet.RowsUsed().Where(r => r.RowNumber() > header.RowNumber())
            .Select(r => (r.Cell(1).GetString(), r.Cell(3).GetValue<decimal>(), r.Cell(5).GetValue<decimal>(), r.Cell(15).GetValue<decimal>()))
            .Should().Equal(("FR", 5m, 2.5m, 5m), ("HW", 1106.25m, 553.13m, 1106.25m), ("Total", 1111.25m, 555.63m, 1111.25m));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-968")]
    public void Excel_OfTheDetail_HasTheItemColumns_InsteadOfTheClass()
    {
        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Print with { Detail = true, Rows = DetailRows }, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("Monthly Average Sales Detail");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Item Code");
        (header.Cell(2).GetString(), header.Cell(3).GetString(), header.Cell(16).GetString())
            .Should().Be(("Item Name", "This Year Qty", "1Y Amount"));
        sheet.RowsUsed().Where(r => r.RowNumber() > header.RowNumber())
            .Select(r => (r.Cell(1).GetString(), r.Cell(2).GetString(), r.Cell(3).GetValue<decimal>(), r.Cell(16).GetValue<decimal>()))
            .Should().Equal(("BOLT", "Hex Bolt", 10m, 100m), ("NUT", "Nut", 2m, 1006.25m), ("Total", "", 12m, 1106.25m));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-967")]
    public async Task Pdf_HasTheTitleConditionsRowsAndTotal()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("월평균매출").And.Contain("기준일").And.Contain("월평균금액").And.Contain("합계").And.Contain("1,111.25")
            .And.Contain("555.63");
        text.IndexOf("FR", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("HW", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-968")]
    public async Task Pdf_OfTheDetail_ShowsTheItems()
    {
        var pdf = await Document.PdfAsync(Print with { Detail = true, Rows = DetailRows }, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("MonthlyAverageSalesDetail").And.Contain("BOLT").And.Contain("HexBolt").And.Contain("1,006.25");
    }
}
