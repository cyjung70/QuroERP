using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Infrastructure.Reports.Mm;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The AP status report (MM-UC-022) as PDF with real Chromium: the screen's rows with their bucket titles for the bucket days, a total
/// per currency with its own decimals and the base total (MM-BR-972, MM-BR-974, MM-BR-981).
/// </summary>
public class ApStatusDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private ApStatusDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "MM-UT-974"), Trait("Id", "MM-UT-981"), Trait("Rule", "MM-BR-972")]
    public async Task Pdf_HasTheRowsWithTheirBucketForN_ACurrencyTotalEach_AndTheBaseTotal()
    {
        var report = new ApStatusReportDto(
            new DateOnly(2026, 12, 5), 45, "USD",
            [
                new(2, 1, "INV", new(2026, 11, 1), "VI2611000001", 10, "MAPLE SUPPLY", "M-902", new(2026, 12, 1), 4, "KRW", 1_350_000m, 1_350_000m),
                new(1, 4, "INV", new(2026, 6, 2), "VI2606000001", 10, "MAPLE SUPPLY", "M-881", new(2026, 7, 1), 157, "USD", 500m, 340m),
            ],
            [new("KRW", 1_350_000m, 1_350_000m), new("USD", 500m, 340m)], new("USD", 1499m, 1339m));
        var print = new ApStatusPrint(new PrintCompany("Demo Trading", [], null, null), [new("Print.ApStatus.CurDt", "12/5/2026")], report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("AccountsPayableStatus").And.Contain("MAPLESUPPLY").And.Contain("VI2611000001").And.Contain("M-881")
            .And.Contain("1–45").And.Contain("Over135").And.Contain("TotalKRW").And.Contain("1,350,000").And.NotContain("1,350,000.00")
            .And.Contain("TotalUSD").And.Contain("340.00").And.Contain("Totalinbasecurrency(USD)").And.Contain("1,339.00");
    }

    [Fact, Trait("Id", "MM-UT-974")]
    public async Task Pdf_InKorean_WithoutRows_SaysSo()
    {
        var report = new ApStatusReportDto(new DateOnly(2026, 12, 5), 30, "USD", [], [], new("USD", 0, 0));
        var print = new ApStatusPrint(new PrintCompany("Demo Trading", [], null, null), [], report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("매입채무현황").And.Contain("조회된행이없습니다.");
    }
}
