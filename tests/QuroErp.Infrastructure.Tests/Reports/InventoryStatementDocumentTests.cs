using System.Globalization;
using ClosedXML.Excel;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Infrastructure.Reports;
using QuroErp.Infrastructure.Reports.Mm;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>The inventory statement (MM-UC-014, MM-UC-015) as PDF with real Chromium and as XLSX: the screen's rows and a total.</summary>
public class InventoryStatementDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly InventoryStatementRowDto[] Rows =
    [
        new("CB", null, null, null, 1m, 2m, 0m, 0m, 3m, 6m, 7m, 0m),
        new("HW", null, null, null, 10m, 5m, 4m, 2m, 13m, 26m, 55m, 30.5m),
    ];

    private static readonly InventoryStatementPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null), false,
        [new InventoryStatementCondition("Print.InventoryStatement.CurDt", "11/20/2026")], Rows, 2, 2);

    private InventoryStatementDocument Document => new(fixture.Renderer, new ExcelWriter());

    [Fact, Trait("Id", "MM-UC-014-T03"), Trait("Rule", "MM-BR-657")]
    public void Excel_HasOneRowPerScreenRow_AndATotal()
    {
        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Print, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Item Class");
        header.Cell(2).GetString().Should().Be("Carry Over");
        var lines = sheet.RowsUsed().Where(r => r.RowNumber() > header.RowNumber())
            .Select(r => (Class: r.Cell(1).GetString(), Onhand: r.Cell(6).GetValue<decimal>(), Sales: r.Cell(9).GetValue<decimal>()))
            .ToList();
        lines.Should().Equal(("CB", 3m, 0m), ("HW", 13m, 30.5m), ("Total", 16m, 30.5m));
    }

    [Fact, Trait("Id", "MM-UC-015-T03"), Trait("Rule", "MM-BR-658")]
    public void Excel_OfTheDetail_HasTheItemCodeAndName()
    {
        InventoryStatementRowDto[] rows = [new("HW", 1, "BOLT", "Hex Bolt", 1m, 0m, 0m, 0m, 1m, 0m, 0m, 0m)];

        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Print with { Detail = true, Rows = rows }, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("Inventory Statement Detail");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Item Class");
        (header.Cell(2).GetString(), header.Cell(3).GetString()).Should().Be(("Item Code", "Item Name"));
        sheet.CellsUsed().Select(c => c.GetString()).Should().Contain(["BOLT", "Hex Bolt"]);
    }

    [Fact, Trait("Id", "MM-UC-014-T03"), Trait("Rule", "MM-BR-657")]
    public async Task Pdf_HasTheTitleConditionsRowsAndTotal()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("재고수불부").And.Contain("기준일").And.Contain("합계").And.Contain("30.50").And.Contain("16.00");
        text.IndexOf("CB", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("HW", StringComparison.Ordinal));
    }
}
