using System.Globalization;
using ClosedXML.Excel;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Infrastructure.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// A sales analysis view (SD-UC-011, SD-UC-018) as PDF with real Chromium and as XLSX: the view's columns, the screen's rows, the
/// subtotal rows and a total (SD-BR-969).
/// </summary>
public class SalesAnalysisDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private const string P = "Print.SalesAnalysis.";

    private static readonly SalesAnalysisPrint Customer = new(
        new PrintCompany("Demo Trading", [], null, null), P + "Title.Customer",
        [new SalesAnalysisCondition(P + "Period", "11/28/2026 ~ 12/5/2026")],
        [new(P + "CName"), new(P + "Amount", Number: true, Decimals: 2), new(P + "Type"), new(P + "Rep")],
        [
            new(["ALPHA TRADING", new SalesAnalysisNumber(1000m, 2), new SalesAnalysisText(P + "Type.IV"), "KIM"]),
            new(["ALPHA TRADING", new SalesAnalysisNumber(-20.5m, 2), new SalesAnalysisText(P + "Type.CM"), "KIM"]),
        ],
        new SalesAnalysisRow([new SalesAnalysisText(P + "Total"), new SalesAnalysisNumber(979.5m, 2), null, null], Subtotal: true));

    private static readonly SalesAnalysisPrint RepDetail = Customer with
    {
        TitleKey = P + "Title.RepDetail",
        Columns = [new(P + "Rep"), new(P + "DnNo"), new(P + "Amount", Number: true, Decimals: 2)],
        Rows =
        [
            new(["KIM", "IV0000001", new SalesAnalysisNumber(100m, 2)]),
            new(["KIM", new SalesAnalysisText(P + "Subtotal"), new SalesAnalysisNumber(100m, 2)], Subtotal: true),
            new([new SalesAnalysisText(P + "NoRep"), "IV0000002", new SalesAnalysisNumber(30m, 2)]),
            new([new SalesAnalysisText(P + "NoRep"), new SalesAnalysisText(P + "Subtotal"), new SalesAnalysisNumber(30m, 2)], Subtotal: true),
        ],
        Total = new SalesAnalysisRow([new SalesAnalysisText(P + "Total"), null, new SalesAnalysisNumber(130m, 2)], Subtotal: true),
    };

    private SalesAnalysisDocument Document => new(fixture.Renderer, new ExcelWriter());

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-952")]
    public void Excel_HasTheViewsColumns_TheRowsInTheUsersLanguage_AndATotal()
    {
        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Customer, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("Sales by Customer");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Customer");
        (header.Cell(2).GetString(), header.Cell(3).GetString(), header.Cell(4).GetString()).Should().Be(("Amount", "Type", "Sales Rep"));
        sheet.RowsUsed().Where(r => r.RowNumber() > header.RowNumber())
            .Select(r => (r.Cell(1).GetString(), r.Cell(2).GetValue<decimal>(), r.Cell(3).GetString()))
            .Should().Equal(("ALPHA TRADING", 1000m, "Invoice"), ("ALPHA TRADING", -20.5m, "Credit Memo"), ("Total", 979.5m, ""));
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-952")]
    public async Task Pdf_HasTheTitleConditionsRowsAndTotal()
    {
        var pdf = await Document.PdfAsync(Customer, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("고객별매출").And.Contain("문서일").And.Contain("송장").And.Contain("CreditMemo").And.Contain("합계")
            .And.Contain("1,000.00").And.Contain("979.50");
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-955")]
    public async Task Pdf_OfTheRepDetail_HasASubtotalPerRep()
    {
        var pdf = await Document.PdfAsync(RepDetail, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("SalesbyRepDetail").And.Contain("Subtotal").And.Contain("NoSalesRep").And.Contain("130.00");
        text.IndexOf("IV0000001", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("IV0000002", StringComparison.Ordinal));
    }
}
