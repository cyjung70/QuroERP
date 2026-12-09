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
/// The Credit Memo reason report (SD-UC-010) as PDF with real Chromium and as XLSX: the screen's rows and a total (SD-BR-964,
/// SD-BR-969).
/// </summary>
public class CreditMemoReasonDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly CreditMemoReasonRowDto[] Rows =
    [
        new(10, "ALPHA TRADING", 2, 0, 1, 1, 0, 0, 0, 0, 1250.5m),
        new(20, "BETA STORES", 0, 1, 0, 0, 0, 0, 0, 3, 30m),
    ];

    private static readonly CreditMemoReasonPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null), [new CreditMemoReasonCondition("Print.CreditMemoReason.Period", "10/10/2026 ~ 12/9/2026")],
        Rows, 2);

    private CreditMemoReasonDocument Document => new(fixture.Renderer, new ExcelWriter());

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-964")]
    public void Excel_HasOneRowPerCustomer_WithTheReasonColumns_AndATotal()
    {
        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Print, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("Credit Memo Reasons");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Customer");
        Enumerable.Range(1, 10).Select(i => header.Cell(i).GetString()).Should().Equal(
            "Customer", "Broken", "Price Adjustment", "Defective Merchandise", "Wrong Order", "Wrong Shipment", "Unsatisfactory Design",
            "Unsatisfactory Price", "Exchange", "Amount");
        sheet.RowsUsed().Where(r => r.RowNumber() > header.RowNumber())
            .Select(r => (r.Cell(1).GetString(), r.Cell(2).GetValue<int>(), r.Cell(9).GetValue<int>(), r.Cell(10).GetValue<decimal>()))
            .Should().Equal(("ALPHA TRADING", 2, 0, 1250.5m), ("BETA STORES", 0, 3, 30m), ("Total", 2, 3, 1280.5m));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-964")]
    public async Task Pdf_HasTheTitleConditionsRowsAndTotal()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("CreditMemo사유현황").And.Contain("파손").And.Contain("교환").And.Contain("합계").And.Contain("1,280.50");
        text.IndexOf("ALPHA", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("BETA", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-964")]
    public async Task Pdf_WithoutRows_SaysSo()
    {
        var pdf = await Document.PdfAsync(Print with { Rows = [] }, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text));
        text.Should().Contain("No rows found.");
    }
}
