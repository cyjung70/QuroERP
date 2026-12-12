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

/// <summary>The item stock list (MM-UC-009) as PDF with real Chromium and as XLSX: the screen's conditions, rows and columns.</summary>
public class ItemListDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly ItemListRowDto[] Rows =
    [
        new(1, "BOLT", "Hex Bolt", "HW", false, 12m, 20m, 3m, 1.5m, 4m, "A-01", "880001", true),
        new(2, "NUT", "Nut", "HW", true, -2m, null, null, null, 0m, null, null, false),
    ];

    private static readonly ItemListPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null),
        [
            new ItemListCondition("Print.ItemList.ItemType", "INVENTORY"),
            new ItemListCondition("Print.ItemList.StockOption", "Print.ItemList.StockOption.Minus", ValueIsKey: true),
        ],
        Rows, 2, 3);

    private ItemListDocument Document => new(fixture.Renderer, new ExcelWriter());

    [Fact, Trait("Id", "MM-UT-653"), Trait("Rule", "MM-BR-653")]
    public void Excel_HasTheScreensColumnsAndRows_AndTheConditions()
    {
        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Print, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("Item List");
        sheet.CellsUsed().Select(c => c.GetString()).Should().Contain(["Stock Option", "Stock < 0", "INVENTORY"]);
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Not Used");
        Enumerable.Range(2, 10).Select(i => header.Cell(i).GetString()).Should().Equal(
            "Item Class", "Item Code", "Item Name", "On Hand", "Reorder Point", "Sales Price", "F.O.B", "Sales Qty (This Month)", "Location",
            "Bar Code");
        var lines = sheet.RowsUsed().Where(r => r.RowNumber() > header.RowNumber())
            .Select(r => (Unused: r.Cell(1).GetString(), Code: r.Cell(3).GetString(), Onhand: r.Cell(5).GetValue<decimal>(),
                Reorder: r.Cell(6).GetString(), Fob: r.Cell(8).GetString(), Bar: r.Cell(11).GetString()))
            .ToList();
        lines.Should().Equal(("", "BOLT", 12m, "20", "1.5", "880001"), ("Y", "NUT", -2m, "", "", ""));
    }

    [Fact, Trait("Id", "MM-UT-652"), Trait("Rule", "MM-BR-652")]
    public async Task Pdf_HasTheTitleConditionsAndRows()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("품목재고목록").And.Contain("재고<0").And.Contain("현재고").And.Contain("재주문점").And.Contain("20.00").And.Contain("1.500").And.Contain("-2.00")
            .And.Contain("880001");
        text.IndexOf("BOLT", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("NUT", StringComparison.Ordinal));
    }
}
