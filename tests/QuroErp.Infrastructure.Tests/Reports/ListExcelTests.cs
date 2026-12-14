using System.Globalization;
using ClosedXML.Excel;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Infrastructure.Reports;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>The list sheet of an M list API (screen-templates.md 2 "엑셀"): titles from resource keys, every row, typed cells.</summary>
public class ListExcelTests
{
    private sealed record Row(string Code, decimal Qty, DateOnly Date);

    private static readonly ListExcelColumn<Row>[] Columns =
    [
        new("Print.InventoryStatement.ItemClass", r => r.Code),
        new("Print.InventoryStatement.OnhandQty", r => r.Qty, 2),
        new("Missing.Key", r => r.Date),
    ];

    private static XLWorkbook Open(byte[] content) => new(new MemoryStream(content));

    [Fact]
    public void Write_HasTheTitlesInTheUserLanguage_AndEveryRow()
    {
        Row[] rows = [new("A", 1.5m, new DateOnly(2026, 12, 1)), new("B", 2m, new DateOnly(2026, 12, 2)), new("C", 3m, new DateOnly(2026, 12, 3))];

        using var workbook = Open(new ListExcel(new ExcelWriter()).Write("Print.InventoryStatement.Title", Columns, rows, new CultureInfo("ko")));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("재고 수불부");
        sheet.Row(1).Cell(1).GetString().Should().Be("품목군");
        sheet.Row(1).Cell(3).GetString().Should().Be("Missing.Key", "a missing key shows the key");
        sheet.RowsUsed().Skip(1).Select(r => r.Cell(1).GetString()).Should().Equal("A", "B", "C");
        sheet.Cell(2, 2).DataType.Should().Be(XLDataType.Number);
        sheet.Cell(2, 2).GetValue<decimal>().Should().Be(1.5m);
        sheet.Cell(2, 3).DataType.Should().Be(XLDataType.DateTime);
    }

    [Fact]
    public void Write_PutsTheConditionsOnTop_AndKeepsAFormulaAsText()
    {
        Row[] rows = [new("=1+1", 0m, new DateOnly(2026, 12, 1))];
        (string, object?)[] conditions = [("Print.InventoryStatement.ItemClass", "HW"), ("Print.InventoryStatement.OnhandQty", null)];

        using var workbook = Open(new ListExcel(new ExcelWriter()).Write("Print.InventoryStatement.Title", Columns, rows, new CultureInfo("en"), conditions));

        var sheet = workbook.Worksheets.Single();
        (sheet.Cell(1, 1).GetString(), sheet.Cell(1, 2).GetString()).Should().Be(("Item Class", "HW"));
        sheet.Cell(3, 1).GetString().Should().Be("Item Class", "a condition without a value is left out, then a blank row");
        sheet.Cell(4, 1).HasFormula.Should().BeFalse();
        sheet.Cell(4, 1).GetString().Should().Be("=1+1");
    }
}
