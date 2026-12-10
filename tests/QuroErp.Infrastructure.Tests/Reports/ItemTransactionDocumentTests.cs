using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Infrastructure.Reports.Mm;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>The item transaction report (MM-UC-025) as PDF with real Chromium: the conditions and the screen's rows.</summary>
public class ItemTransactionDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly ItemTransactionRowDto[] Rows =
    [
        new(new DateOnly(2026, 11, 15), "TR-0001", "TR", 4, null, "MAIN", -2m, 0m, null),
        new(new DateOnly(2026, 11, 10), "IV-0001", "IV", 3, "Customer B", "MAIN", -3m, 60.5m, "USD"),
        new(new DateOnly(2026, 11, 1), "PO-0001", "PO", 1, "Vendor A", "MAIN", 10m, 1500m, "KRW"),
    ];

    private static readonly ItemTransactionPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null),
        [new ItemTransactionCondition("Print.ItemTransaction.Item", "BOLT Hex Bolt"),
         new ItemTransactionCondition("Print.ItemTransaction.Period", "11/01/2026 ~ 11/30/2026")],
        Rows, 2, "USD", new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 });

    private ItemTransactionDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "MM-UC-025-T07"), Trait("Rule", "MM-BR-819")]
    public async Task Pdf_HasTheTitleConditionsAndRowsInOrder()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("품목거래내역").And.Contain("BOLTHexBolt").And.Contain("창고이동").And.Contain("매출송장")
            .And.Contain("-3.00").And.Contain("60.50").And.Contain("1,500").And.NotContain("1,500.00");
        text.IndexOf("TR-0001", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("IV-0001", StringComparison.Ordinal));
        text.IndexOf("IV-0001", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("PO-0001", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "MM-UC-025-T01")]
    public async Task Pdf_WithoutRows_SaysSo_InEnglish()
    {
        var pdf = await Document.PdfAsync(Print with { Rows = [] }, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text));
        text.Should().Contain("Item Transactions").And.Contain("No transactions found.");
    }
}
