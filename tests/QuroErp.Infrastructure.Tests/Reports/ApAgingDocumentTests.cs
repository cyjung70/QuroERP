using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Infrastructure.Reports.Mm;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The AP aging report (MM-UC-021) as PDF with real Chromium: the screen's rows, a total per currency with its own decimals and the
/// base total, and bucket titles for the bucket days (MM-BR-972, MM-BR-981).
/// </summary>
public class ApAgingDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly ApAgingAmountsDto Usd = new(500m, 160m, 340m, 0m, 340m, 0m, 0m, 0m);
    private static readonly ApAgingAmountsDto Krw = new(1_350_000m, 0m, 1_350_000m, 0m, 0m, 0m, 0m, 1_350_000m);
    private static readonly ApAgingAmountsDto Base = new(1499m, 160m, 1339m, 0m, 340m, 0m, 0m, 999m);

    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private ApAgingDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "MM-UT-973"), Trait("Id", "MM-UT-981"), Trait("Rule", "MM-BR-972")]
    public async Task Pdf_HasTheBucketTitlesForN_ACurrencyTotalEach_AndTheBaseTotal()
    {
        var report = new ApAgingReportDto(
            new DateOnly(2026, 12, 5), 45, "USD",
            [new(10, "MAPLE SUPPLY", "KRW", Krw), new(10, "MAPLE SUPPLY", "USD", Usd)], [new("KRW", Krw), new("USD", Usd)], Base);
        var print = new ApAgingPrint(new PrintCompany("Demo Trading", [], null, null), [new("Print.ApAging.CurDt", "12/5/2026")], report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("AccountsPayableAging").And.Contain("MAPLESUPPLY").And.Contain("1–45").And.Contain("91–135")
            .And.Contain("Over135").And.Contain("TotalKRW").And.Contain("1,350,000").And.NotContain("1,350,000.00")
            .And.Contain("TotalUSD").And.Contain("340.00").And.Contain("Totalinbasecurrency(USD)").And.Contain("1,339.00");
    }

    [Fact, Trait("Id", "MM-UT-973")]
    public async Task Pdf_InKorean_WithoutRows_SaysSo()
    {
        var report = new ApAgingReportDto(new DateOnly(2026, 12, 5), 30, "USD", [], [], new(0, 0, 0, 0, 0, 0, 0, 0));
        var print = new ApAgingPrint(new PrintCompany("Demo Trading", [], null, null), [], report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("매입채무연령분석").And.Contain("조회된행이없습니다.");
    }
}
