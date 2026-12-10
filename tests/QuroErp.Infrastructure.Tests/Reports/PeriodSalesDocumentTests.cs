using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The period sales report (SD-UC-019) as PDF with real Chromium: the conditions, the row basis's text columns, sales and credit per
/// month and the total row (SD-BR-965, SD-BR-966).
/// </summary>
public class PeriodSalesDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly decimal[] NoMonths = [0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m];

    private static readonly PeriodSalesRowDto[] Rows =
    [
        new(10, "ALPHA TRADING", "US", "CA", "BOLT", null, 1200.5m, 0m, 1200.5m, [1200.5m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m], NoMonths),
        new(20, "BETA STORES", "KR", null, "NUT", null, 0m, 50m, -50m, NoMonths, [0m, 0m, 50m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m]),
    ];

    private static readonly PeriodSalesPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null), [new PeriodSalesCondition("Print.PeriodSales.Yyyy", "2026")],
        PeriodSalesView.CustomerRegionClass, Rows, "USD", 2);

    private PeriodSalesDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-965"), Trait("Rule", "SD-BR-965")]
    public async Task Pdf_HasTheConditionsTheTextColumnsTheMonthsAndTheTotal()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        var text = Text(pdf);
        text.Should().Contain("PeriodSales").And.Contain("2026").And.Contain("Customer×Region×Class").And.Contain("Jan").And.Contain("Dec")
            .And.Contain("TotalActual").And.Contain("1,200.50").And.Contain("1,150.50").And.Contain("KR");
        text.IndexOf("ALPHA", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("BETA", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "SD-UT-966"), Trait("Rule", "SD-BR-966")]
    public async Task Pdf_OfTheRepRowBasis_PrintsTheNoRepRow_InTheUsersLanguage()
    {
        var pdf = await Document.PdfAsync(Print with { View = PeriodSalesView.Rep }, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        var text = Text(pdf);
        text.Should().Contain("기간별매출").And.Contain("담당자없음").And.Contain("합계").And.NotContain("ALPHA");
    }

    private static string Text(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
    }
}
