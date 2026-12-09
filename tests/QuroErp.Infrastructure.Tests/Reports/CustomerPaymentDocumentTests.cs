using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The customer payment list (SD-UC-037) as PDF with real Chromium: the screen's rows with the payment method and the reference
/// number apart, and a total per currency with its own decimals (SD-BR-806).
/// </summary>
public class CustomerPaymentDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private CustomerPaymentDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-806"), Trait("Id", "SD-UC-037-T03"), Trait("Rule", "SD-BR-806")]
    public async Task Pdf_HasTheRowsWithMethodAndReferenceApart_AndACurrencyTotalEach()
    {
        var report = new CustomerPaymentReportDto(
            new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30),
            [
                new(3, 10, "ACME", "CR2611000003", new(2026, 11, 1), "COD CHECK", "CHK-1001", "first", "USD", 125.5m),
                new(2, 20, "BLUE MART", "CR2611000001", new(2026, 11, 15), "WIRE", "W-77", null, "KRW", 500_000m),
            ],
            [new("KRW", 500_000m), new("USD", 125.5m)]);
        var print = new CustomerPaymentPrint(
            new PrintCompany("Demo Trading", [], null, null), [new("Print.CustomerPayment.Period", "11/1/2026 ~ 11/30/2026")], report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("CustomerPayments").And.Contain("ACME").And.Contain("CR2611000003").And.Contain("CODCHECK")
            .And.Contain("CHK-1001").And.Contain("PaymentMethod").And.Contain("Reference").And.Contain("TotalKRW").And.Contain("500,000")
            .And.NotContain("500,000.00").And.Contain("TotalUSD").And.Contain("125.50");
    }

    [Fact, Trait("Id", "SD-UT-806")]
    public async Task Pdf_InKorean_WithoutRows_SaysSo()
    {
        var report = new CustomerPaymentReportDto(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), [], []);
        var print = new CustomerPaymentPrint(new PrintCompany("Demo Trading", [], null, null), [], report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("고객입금목록").And.Contain("조회된행이없습니다.");
    }
}
