using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>The US Sales Tax report (SD-UC-049) as PDF with real Chromium: the conditions, the screen's rows and a total (SD-BR-982).</summary>
public class SalesTaxDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly SalesTaxReportDto Report = new(
        new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "USD",
        [
            new SalesTaxRowDto("CA", null, null, null, "R-100", 0m, 400m, 0m),
            new SalesTaxRowDto("CA", 1, "CA-LA", "Los Angeles", null, 1250.5m, 0m, 118.8m),
            new SalesTaxRowDto("NY", 3, "NY-NYC", "New York City", null, 300m, 0m, 26.63m),
        ],
        new SalesTaxTotalDto(1550.5m, 400m, 145.43m));

    private static readonly SalesTaxPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null),
        [new SalesTaxCondition("Print.SalesTax.Period", "11/1/2026 ~ 11/30/2026"), new SalesTaxCondition("Print.SalesTax.StateCode", "CA")],
        Report, 2);

    private SalesTaxDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-982"), Trait("Rule", "SD-BR-982")]
    public async Task Pdf_HasTheTitleConditionsRowsAndTotal()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text));
        text.Should().Contain("Sales Tax Report").And.Contain("Taxable Sales").And.Contain("Exempt Sales").And.Contain("R-100")
            .And.Contain("Los Angeles").And.Contain("1,550.50").And.Contain("145.43").And.Contain("USD");
        text.IndexOf("Los Angeles", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("New York City", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "SD-UT-982"), Trait("Rule", "SD-BR-982")]
    public async Task Pdf_InKorean_HasTheKoreanTitles()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("과세매출").And.Contain("면세매출").And.Contain("면세증명서번호").And.Contain("합계");
    }

    [Fact, Trait("Id", "SD-UT-982"), Trait("Rule", "SD-BR-982")]
    public async Task Pdf_WithoutRows_SaysSo()
    {
        var empty = Print with { Report = Report with { Rows = [], Total = new SalesTaxTotalDto(0m, 0m, 0m) } };

        var pdf = await Document.PdfAsync(empty, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        string.Concat(document.GetPages().Select(p => p.Text)).Should().Contain("No rows found.");
    }
}
