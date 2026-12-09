using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The monthly report (SD-UC-043) as PDF with real Chromium: the as-of date, the period columns and the screen's rows in the base
/// currency with its decimals (SD-BR-811).
/// </summary>
public class MonthlyReportDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly MonthlyReportDto Report = new(
        new DateOnly(2026, 12, 15), "USD", new DateOnly(2026, 1, 1), new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31),
        new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 1),
        [
            new("Sales", 1_879m, 500m, -20m, 999m),
            new("Invoice", 1_899m, 500m, 0m, 999m),
            new("CreditMemo", -20m, 0m, -20m, 0m),
            new("AppliedCredit", 20m, 0m, 0m, 20m),
            new("GoodsReceipt", 399.9m, 300m, 0m, 99.9m),
            new("ApBalance", 49.9m, 300m, 150m, 49.9m),
            new("Payment", 300m, 0m, 100m, 200m),
            new("Inventory", 90m, 1_000m, 1_150.5m, 90m),
            new("ArBalance", 809.5m, 500m, 310m, 809.5m),
            new("Receipt", 659.5m, 0m, 160m, 499.5m),
        ]);

    private MonthlyReportDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-811"), Trait("Rule", "SD-BR-811")]
    public async Task Pdf_HasTheAsOfDate_ThePeriodColumns_AndEveryItem()
    {
        var print = new MonthlyReportPrint(
            new PrintCompany("Demo Trading", [], null, null),
            [new("Print.MonthlyReport.CurDt", "12/15/2026"), new("Print.MonthlyReport.CurrencyCode", "USD")], Report, 2);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en-US"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("MonthlyReport").And.Contain("12/15/2026").And.Contain("ThisYear").And.Contain("PrevMonth")
            .And.Contain("10/1/2026").And.Contain("10/31/2026").And.Contain("Sales").And.Contain("CreditMemo")
            .And.Contain("APBalance").And.Contain("ARBalance").And.Contain("Inventory").And.Contain("1,879.00").And.Contain("-20.00")
            .And.Contain("1,150.50").And.Contain("809.50");
    }

    [Fact, Trait("Id", "SD-UT-811")]
    public async Task Pdf_InKorean_HasTheKoreanItems()
    {
        var print = new MonthlyReportPrint(new PrintCompany("Demo Trading", [], null, null), [], Report, 2);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("월간리포트").And.Contain("매출채권잔액").And.Contain("매입채무잔액").And.Contain("재고금액");
    }
}
