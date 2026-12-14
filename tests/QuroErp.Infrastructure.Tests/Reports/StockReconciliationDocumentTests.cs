using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Infrastructure.Reports.Mm;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>The stock reconciliation (MM-UC-019) as PDF with real Chromium: the conditions and the screen's rows.</summary>
public class StockReconciliationDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly StockReconciliationPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null), [new InventoryStatementCondition("Print.StockReconciliation.Warehouse", "MAIN")],
        true,
        [
            new("WAREHOUSE", 1, "BOLT", "Hex Bolt", 1, "MAIN", 7m, 5m, 2m),
            new("ITEM", 2, "NUT", "Nut", null, null, 6m, 7m, -1m),
        ],
        3);

    private StockReconciliationDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "MM-UC-019-T02"), Trait("Id", "MM-UC-019-T03"), Trait("Rule", "MM-BR-605")]
    public async Task Pdf_HasTheTitleConditionsAndRows()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        var text = Text(pdf);
        text.Should().Contain("재고대사점검").And.Contain("창고").And.Contain("MAIN").And.Contain("차이만").And.Contain("원장잔고")
            .And.Contain("품목합계").And.Contain("7.000").And.Contain("-1.000");
        text.Should().NotContain("차이없음");
        text.IndexOf("BOLT", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("NUT", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "MM-UC-019-T01"), Trait("Rule", "MM-BR-605")]
    public async Task Pdf_WithoutADifference_SaysSo()
    {
        var pdf = await Document.PdfAsync(Print with { Rows = [] }, PrintPaper.A4, new CultureInfo("en"), CancellationToken.None);

        Text(pdf).Should().Contain("StockReconciliation").And.Contain("Nodifferences");
    }

    private static string Text(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
    }
}
