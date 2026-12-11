using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Infrastructure.Reports.Mm;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>The inventory aging report (MM-UC-012, MM-UC-013) as PDF with real Chromium: the screen's rows, term titles and a total.</summary>
public class InventoryAgingDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly InventoryAgingRowDto[] Rows =
    [
        new("CB", null, null, null, 0m, 0m, 0m, 7m, 0m, 0m),
        new("HW", null, null, null, 10m, 4m, 0m, 0m, 0m, 2.5m),
    ];

    private static readonly InventoryAgingPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null), false,
        [new InventoryAgingCondition("Print.InventoryAging.CurDt", "11/20/2026")], 15, Rows, 2);

    private InventoryAgingDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "MM-UC-012-T03"), Trait("Rule", "MM-BR-655")]
    public async Task Pdf_HasTheTitleConditionsTermTitlesRowsAndTotal()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("재고연령분석").And.Contain("기준일").And.Contain("합계")
            .And.Contain("1~15").And.Contain("61~75").And.Contain(">75").And.Contain("10.00").And.Contain("2.50");
        text.IndexOf("CB", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("HW", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "MM-UC-013-T03"), Trait("Rule", "MM-BR-656")]
    public async Task Pdf_OfTheDetail_HasTheItemCodeAndName()
    {
        InventoryAgingRowDto[] rows = [new("HW", 1, "BOLT", "Hex Bolt", 10m, 0m, 0m, 0m, 0m, 0m)];

        var pdf = await Document.PdfAsync(Print with { Detail = true, Rows = rows, Terms = 30 }, PrintPaper.A4, new CultureInfo("en"),
            CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("InventoryAgingDetail").And.Contain("ItemCode").And.Contain("BOLT").And.Contain("HexBolt")
            .And.Contain("121~150").And.Contain(">150");
    }
}
