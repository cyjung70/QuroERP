using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Infrastructure.Reports.Mm;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The vendor center (MM-UC-026) as PDF with real Chromium: the conditions and the screen's rows, each amount with its currency's
/// decimals (MM-BR-977, BC-BR-421).
/// </summary>
public class VendorCenterDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly IReadOnlyList<VendorCenterRowDto> Rows =
    [
        new(1, "ALPHA SUPPLY", "KRW", 1_350_000m),
        new(1, "ALPHA SUPPLY", "USD", 460m),
        new(2, "BETA PARTS", "USD", 0m),
    ];

    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private VendorCenterDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "MM-UT-977"), Trait("Rule", "MM-BR-977")]
    public async Task Pdf_HasTheConditions_AndEachVendorsAmountDue()
    {
        var print = new VendorCenterPrint(
            new PrintCompany("Demo Trading", [], null, null),
            [new("Print.VendorCenter.VName", "AL"), new("Print.VendorCenter.ValidFlag", "Print.VendorCenter.ValidFlag.Y", ValueIsKey: true)],
            Rows, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("VendorCenter").And.Contain("ActiveUsed").And.Contain("ALPHASUPPLY").And.Contain("BETAPARTS")
            .And.Contain("1,350,000").And.NotContain("1,350,000.00").And.Contain("460.00").And.Contain("0.00").And.Contain("AmtDue");
    }

    [Fact, Trait("Id", "MM-UT-977")]
    public async Task Pdf_WithoutRows_SaysSo_InKorean()
    {
        var print = new VendorCenterPrint(new PrintCompany("Demo Trading", [], null, null), [], [], Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("공급자센터").And.Contain("조회된행이없습니다.");
    }
}
