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
/// The lost sales order report (SD-UC-008, SD-UC-009) as PDF with real Chromium and as XLSX: the screen's rows and a total
/// (SD-BR-969).
/// </summary>
public class LostSalesOrderDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly LostSalesOrderRowDto[] Rows =
    [
        new("EL", 2m, 60m, 0m, 0m, 2m, 60m),
        new("HW", 10m, 1000m, 4m, 400m, 6m, 600.5m),
    ];

    private static readonly LostSalesOrderDetailRowDto[] DetailRows =
    [
        new(1, "HW", "BOLT", "Hex Bolt", "SO0000012", "ALPHA TRADING", new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 20), 25m, 10m, 4m,
            6m, 100.125m, "EUR", 600.25m),
    ];

    private static readonly LostSalesOrderPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null), [new LostSalesOrderCondition("Print.LostSalesOrder.Period", "11/28/2026 ~ 12/5/2026")],
        Rows, null, 2, new Dictionary<string, int> { ["EUR"] = 3 }, 2);

    private LostSalesOrderDocument Document => new(fixture.Renderer, new ExcelWriter());

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-962")]
    public void Excel_HasOneRowPerItemClass_AndATotal()
    {
        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Print, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("Lost Sales Orders");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Item Class");
        Enumerable.Range(2, 6).Select(i => header.Cell(i).GetString()).Should().Equal(
            "SO Qty", "SO Amount", "Shipped Qty", "Shipped Amount", "Lost Qty", "Lost Amount");
        sheet.RowsUsed().Where(r => r.RowNumber() > header.RowNumber())
            .Select(r => (r.Cell(1).GetString(), r.Cell(2).GetValue<decimal>(), r.Cell(7).GetValue<decimal>()))
            .Should().Equal(("EL", 2m, 60m), ("HW", 10m, 600.5m), ("Total", 12m, 660.5m));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-963")]
    public void Excel_OfTheDetail_HasTheLineColumns_AndTheLostTotals()
    {
        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Print with { Rows = null, DetailRows = DetailRows }, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("Lost Sales Order Detail");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Item Class");
        Enumerable.Range(1, 14).Select(i => header.Cell(i).GetString()).Should().Equal(
            "Item Class", "Item Code", "Item Name", "SO No", "Customer", "SO Date", "Due Date", "On Hand Qty", "SO Qty", "Shipped Qty",
            "Lost Qty", "Unit Price", "Currency", "Lost Amount");
        var line = sheet.Row(header.RowNumber() + 1);
        (line.Cell(4).GetString(), line.Cell(8).GetValue<decimal>(), line.Cell(11).GetValue<decimal>(), line.Cell(12).GetValue<decimal>(),
            line.Cell(13).GetString()).Should().Be(("SO0000012", 25m, 6m, 100.125m, "EUR"));
        var total = sheet.Row(header.RowNumber() + 2);
        (total.Cell(1).GetString(), total.Cell(11).GetValue<decimal>(), total.Cell(14).GetValue<decimal>()).Should().Be(("Total", 6m, 600.25m));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-962")]
    public async Task Pdf_HasTheTitleConditionsRowsAndTotal()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("실주현황").And.Contain("수주일").And.Contain("합계").And.Contain("1,060.00").And.Contain("660.50");
        text.IndexOf("EL", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("HW", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-963")]
    public async Task Pdf_OfTheDetail_ShowsThePriceWithItsCurrencysDecimals()
    {
        var pdf = await Document.PdfAsync(Print with { Rows = null, DetailRows = DetailRows }, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("LostSalesOrderDetail").And.Contain("SO0000012").And.Contain("100.125").And.Contain("600.25");
    }
}
