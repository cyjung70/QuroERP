using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The AR status report (SD-UC-034) as PDF with real Chromium: the screen's rows with their bucket titles for the bucket days, a total
/// per currency with its own decimals and the base total (SD-BR-802, SD-BR-804, SD-BR-821).
/// </summary>
public class ArStatusDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private ArStatusDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-804"), Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-802")]
    public async Task Pdf_HasTheRowsWithTheirBucketForN_ACurrencyTotalEach_AndTheBaseTotal()
    {
        var report = new ArStatusReportDto(
            new DateOnly(2026, 12, 5), 45, "USD",
            [
                new(2, 1, "IV", new(2026, 11, 1), "DN0000002", 10, "ALPHA TRADING", new(2026, 12, 1), 4, "KRW", 1_350_000m, 1_350_000m),
                new(1, 4, "IV", new(2026, 6, 2), "DN0000001", 10, "ALPHA TRADING", new(2026, 7, 1), 157, "USD", 500m, 340m),
            ],
            [new("KRW", 1_350_000m, 1_350_000m), new("USD", 500m, 340m)], new("USD", 1499m, 1339m));
        var print = new ArStatusPrint(
            new PrintCompany("Demo Trading", [], null, null), [new("Print.ArStatus.CurDt", "12/5/2026"), new("Print.ArStatus.CurrencyCode", "KRW")],
            report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("AccountsReceivableStatus").And.Contain("ALPHATRADING").And.Contain("DN0000002").And.Contain("Currency")
            .And.Contain("1–45").And.Contain("Over135").And.Contain("TotalKRW").And.Contain("1,350,000").And.NotContain("1,350,000.00")
            .And.Contain("TotalUSD").And.Contain("340.00").And.Contain("Totalinbasecurrency(USD)").And.Contain("1,339.00");
    }

    [Fact, Trait("Id", "SD-UT-804")]
    public async Task Pdf_InKorean_WithoutRows_SaysSo()
    {
        var report = new ArStatusReportDto(new DateOnly(2026, 12, 5), 30, "USD", [], [], new("USD", 0, 0));
        var print = new ArStatusPrint(new PrintCompany("Demo Trading", [], null, null), [], report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("매출채권현황").And.Contain("조회된행이없습니다.");
    }
}
