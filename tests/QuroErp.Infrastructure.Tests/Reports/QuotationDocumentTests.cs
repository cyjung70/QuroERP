using System.Globalization;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Quotations;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Sd.Quotations;
using QuroErp.Infrastructure.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>The quotation form (SD-BR-659) as PDF with real Chromium.</summary>
public class QuotationDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly QuotationPrint Print = new(
        new PrintCompany("Quro Trading", ["1 Market St"], "555-0000", "office@example.com"),
        new SalesOrderPrintParty("Blue River Market", ["9 Lake Rd", "Austin TX 73301"], "555-0101"),
        new SalesOrderPrintParty("Blue River Dock", ["2 Pier Rd", "Dallas TX 75001"], "555-0102"),
        new QuotationDto(
            701, "QT2611000001", "OP", 801, "Blue River Market", new DateOnly(2026, 11, 5), new DateOnly(2026, 12, 5), "USD", 1m, false, null,
            "Blue River Dock", "2 Pier Rd", null, "Dallas", "TX", "75001", "USA", "555-0102", "Prices hold for 30 days", "DLR", 909m, 90m, 999m,
            999m, false,
            [
                new QuotationLineDto(9202, 2, 12, "KIT", "Starter Kit", "EA", 2m, 5m, 9m, "A", -10m, 5m, 1, 9m, 0m, 0m, 2m),
                new QuotationLineDto(9201, 1, 11, "BOLT", "Hex Bolt", "EA", 10m, 100m, 900m, "A", -10m, 100m, 1, 900m, 90m, 0m, 10m),
            ],
            DateTimeOffset.UnixEpoch),
        2, 2, 2);

    private static QuotationDocument Document(PdfRenderer renderer) =>
        new(renderer, new PrintTemplateResolver(Path.GetTempPath()), NullLogger<QuotationDocument>.Instance);

    [Fact, Trait("Id", "SD-UT-659"), Trait("Rule", "SD-BR-659"), Trait("Rule", "BC-BR-554")]
    public async Task Quotation_HasPartiesDatesLinesInOrderAndTotals()
    {
        var pdf = await Document(fixture.Renderer).QuotationPdfAsync(Print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        var text = Text(pdf);
        text.Should().Contain("Quotation").And.Contain("QT2611000001").And.Contain("BlueRiverMarket").And.Contain("BlueRiverDock")
            .And.Contain("ValidTo").And.Contain("Pricesholdfor30days").And.Contain("909.00").And.Contain("90.00").And.Contain("999.00");
        text.IndexOf("HexBolt", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("StarterKit", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "SD-UT-659"), Trait("Rule", "SD-BR-659")]
    public async Task Quotation_InKorean_UsesTheKoreanTitle()
    {
        var text = Text(await Document(fixture.Renderer).QuotationPdfAsync(Print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None));

        text.Should().Contain("견적서").And.Contain("유효기간");
    }

    private static string Text(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Concat(string.Concat(document.GetPages().Select(p => p.Text)).Where(c => !char.IsWhiteSpace(c)));
    }
}
