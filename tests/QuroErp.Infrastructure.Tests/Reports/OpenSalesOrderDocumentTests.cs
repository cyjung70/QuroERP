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
/// The open sales order report (SD-UC-006, SD-UC-007) as PDF with real Chromium and as XLSX: the screen's rows and a total
/// (SD-BR-969).
/// </summary>
public class OpenSalesOrderDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly OpenSalesOrderRowDto[] Rows =
    [
        new(10, "ALPHA TRADING", 1000m, 460m, 540m),
        new(20, "BETA STORES", 30.5m, 0m, 30.5m),
    ];

    private static readonly OpenSalesOrderDetailRowDto[] DetailRows =
    [
        new(1, 10, "ALPHA TRADING", "BOLT", "Hex Bolt", "SO0000012", new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 20), 10m, 4m, 6m,
            100.125m, "EUR", 600.25m),
    ];

    private static readonly OpenSalesOrderPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null), [new OpenSalesOrderCondition("Print.OpenSalesOrder.Period", "11/28/2026 ~ 12/5/2026")],
        Rows, null, 2, new Dictionary<string, int> { ["EUR"] = 3 }, 2);

    private OpenSalesOrderDocument Document => new(fixture.Renderer, new ExcelWriter());

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-960")]
    public void Excel_HasOneRowPerCustomer_AndATotal()
    {
        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Print, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("Open Sales Orders");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Customer");
        (header.Cell(2).GetString(), header.Cell(3).GetString(), header.Cell(4).GetString())
            .Should().Be(("SO Amount", "Shipped Amount", "Remaining Amount"));
        sheet.RowsUsed().Where(r => r.RowNumber() > header.RowNumber())
            .Select(r => (r.Cell(1).GetString(), r.Cell(2).GetValue<decimal>(), r.Cell(4).GetValue<decimal>()))
            .Should().Equal(("ALPHA TRADING", 1000m, 540m), ("BETA STORES", 30.5m, 30.5m), ("Total", 1030.5m, 570.5m));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-961")]
    public void Excel_OfTheDetail_HasTheLineColumns_AndTheRemainingTotal()
    {
        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Print with { Rows = null, DetailRows = DetailRows }, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("Open Sales Order Detail");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Customer");
        Enumerable.Range(1, 12).Select(i => header.Cell(i).GetString()).Should().Equal(
            "Customer", "Item Code", "Item Name", "SO No", "SO Date", "Due Date", "SO Qty", "Shipped Qty", "Remaining Qty", "Unit Price",
            "Currency", "Remaining Amount");
        var line = sheet.Row(header.RowNumber() + 1);
        (line.Cell(4).GetString(), line.Cell(9).GetValue<decimal>(), line.Cell(10).GetValue<decimal>(), line.Cell(11).GetString())
            .Should().Be(("SO0000012", 6m, 100.125m, "EUR"));
        sheet.Row(header.RowNumber() + 2).Cell(12).GetValue<decimal>().Should().Be(600.25m);
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-960")]
    public async Task Pdf_HasTheTitleConditionsRowsAndTotal()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("미결수주현황").And.Contain("수주일").And.Contain("합계").And.Contain("1,030.50").And.Contain("570.50");
        text.IndexOf("ALPHA", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("BETA", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-961")]
    public async Task Pdf_OfTheDetail_ShowsThePriceWithItsCurrencysDecimals()
    {
        var pdf = await Document.PdfAsync(Print with { Rows = null, DetailRows = DetailRows }, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("OpenSalesOrderDetail").And.Contain("SO0000012").And.Contain("100.125").And.Contain("600.25");
    }
}
