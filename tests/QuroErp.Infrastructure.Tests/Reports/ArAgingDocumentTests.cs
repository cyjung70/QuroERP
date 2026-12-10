using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The AR aging report (SD-UC-032, SD-UC-033) as PDF with real Chromium: the screen's rows, a total per currency with its own
/// decimals and the base total, and bucket titles for the bucket days (SD-BR-802, SD-BR-821).
/// </summary>
public class ArAgingDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly ArAgingAmountsDto Usd = new(500m, 160m, 340m, 0m, 340m, 0m, 0m, 0m);
    private static readonly ArAgingAmountsDto Krw = new(1_350_000m, 0m, 1_350_000m, 0m, 0m, 0m, 0m, 1_350_000m);
    private static readonly ArAgingAmountsDto Base = new(1499m, 160m, 1339m, 0m, 340m, 0m, 0m, 999m);

    private static readonly ArAgingReportDto<ArAgingRowDto> Summary = new(
        new DateOnly(2026, 12, 5), 45, "USD",
        [new(10, "ALPHA TRADING", "KRW", Krw), new(10, "ALPHA TRADING", "USD", Usd)],
        [new("KRW", Krw), new("USD", Usd)], Base);

    private static readonly ArAgingReportDto<ArAgingDetailRowDto> Detail = new(
        new DateOnly(2026, 12, 5), 30, "USD",
        [
            new(1, 10, "ALPHA TRADING", "IV", "DN0000012", new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1), 34, "USD", Usd),
            new(2, 10, "ALPHA TRADING", "CM", "CM2611000001", new DateOnly(2026, 11, 15), new DateOnly(2026, 11, 15), 20, "USD",
                new(-20m, 0m, -20m, 0m, -20m, 0m, 0m, 0m)),
        ],
        [new("USD", new(480m, 160m, 320m, 0m, 320m, 0m, 0m, 0m))], new(480m, 160m, 320m, 0m, 320m, 0m, 0m, 0m));

    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private ArAgingDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-803"), Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-802")]
    public async Task Pdf_HasTheBucketTitlesForN_ACurrencyTotalEach_AndTheBaseTotal()
    {
        var print = new ArAgingPrint(new PrintCompany("Demo Trading", [], null, null), [new("Print.ArAging.CurDt", "12/5/2026")], Summary, null, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("AccountsReceivableAging").And.Contain("1–45").And.Contain("91–135").And.Contain("Over135")
            .And.Contain("TotalKRW").And.Contain("1,350,000").And.NotContain("1,350,000.00")
            .And.Contain("TotalUSD").And.Contain("340.00").And.Contain("Totalinbasecurrency(USD)").And.Contain("1,339.00");
    }

    [Fact, Trait("Id", "SD-UT-803"), Trait("Id", "SD-UC-033-T02")]
    public async Task Pdf_OfTheDetail_ShowsEachDocument_ACreditMemoNegative()
    {
        var print = new ArAgingPrint(new PrintCompany("Demo Trading", [], null, null), [], null, Detail, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("매출채권연령분석상세").And.Contain("DN0000012").And.Contain("CM2611000001").And.Contain("-20.00")
            .And.Contain("USD합계").And.Contain("320.00");
    }
}
