using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The daily report (SD-UC-042) as PDF with real Chromium: the date, the day's sales per customer with a total per currency in its
/// own decimals, and the day's receipts (SD-BR-810).
/// </summary>
public class DailyReportDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly DailyReportRowDto Receipt = new("CR", 31, "CR0000001", 10, "ALPHA TRADING", "USD", 150m);

    private static readonly DailyReportDto Report = new(
        new DateOnly(2026, 12, 5),
        [
            new("IV", 11, "DN0000001", 10, "ALPHA TRADING", "USD", 500m),
            new("CM", 12, "CM0000001", 10, "ALPHA TRADING", "USD", -30m),
            new("IV", 13, "DN0000002", 20, "BETA STORES", "KRW", 1_350_000m),
            new("GR", 51, "GR0000001", 7, "ACME SUPPLY", "USD", 450m),
            Receipt,
        ],
        [
            new(10, "ALPHA TRADING", "USD", 500m, -30m, 470m),
            new(20, "BETA STORES", "KRW", 1_350_000m, 0m, 1_350_000m),
        ],
        [Receipt]);

    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private DailyReportDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-810"), Trait("Id", "SD-UC-042-T03"), Trait("Rule", "SD-BR-810")]
    public async Task Pdf_HasTheSalesPerCustomer_AndTheReceipts_NotTheOtherDocuments()
    {
        var print = new DailyReportPrint(
            new PrintCompany("Demo Trading", [], null, null), [new("Print.DailyReport.CurDt", "12/5/2026")], Report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("DailyReport").And.Contain("12/5/2026").And.Contain("SalesbyCustomer").And.Contain("ALPHATRADING")
            .And.Contain("500.00").And.Contain("-30.00").And.Contain("470.00").And.Contain("TotalUSD")
            .And.Contain("1,350,000").And.NotContain("1,350,000.00").And.Contain("TotalKRW")
            .And.Contain("Receipts").And.Contain("CR0000001").And.Contain("150.00")
            .And.NotContain("GR0000001").And.NotContain("ACMESUPPLY");
    }

    [Fact, Trait("Id", "SD-UT-810")]
    public async Task Pdf_InKorean_WithoutRows_SaysSo()
    {
        var print = new DailyReportPrint(new PrintCompany("Demo Trading", [], null, null), [],
            Report with { Rows = [], Sales = [], Receipts = [] }, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("일일리포트").And.Contain("고객별매출").And.Contain("조회된행이없습니다.");
    }
}
