using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The customer transaction report (SD-UC-040) as PDF with real Chromium: the customer and period, the screen's rows with their
/// type names, a Credit Memo negative, a receipt's applied Credit and discount, each amount with its currency's decimals
/// (SD-BR-808, BC-BR-421).
/// </summary>
public class CustomerTransactionDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly CustomerTransactionReportDto Report = new(
        10, "ACME", new DateOnly(2026, 8, 11), new DateOnly(2026, 12, 9),
        [
            new("SO", 1, "SO2611000001", new DateOnly(2026, 11, 2), "KRW", 1_350_000m, null, null, null, null, null),
            new("IV", 2, "DN000001", new DateOnly(2026, 11, 5), "USD", null, 1000m, null, 640m, null, null),
            new("CM", 4, "DN000003", new DateOnly(2026, 11, 20), "USD", null, -100m, null, -40m, null, null),
            new("CR", 5, "CR2611000001", new DateOnly(2026, 11, 30), "USD", null, null, 300m, null, 61.5m, 20m),
        ]);

    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private CustomerTransactionDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T01"), Trait("Id", "SD-UC-040-T02"), Trait("Rule", "SD-BR-808")]
    public async Task Pdf_ShowsTheFourTypes_TheCreditMemoNegative_TheReceiptCreditAndDiscount_InEnglish()
    {
        var print = new CustomerTransactionPrint(new PrintCompany("Demo Trading", [], null, null),
            [new("Print.CustomerTransaction.CName", "ACME"), new("Print.CustomerTransaction.FromDt", "8/11/2026")], Report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("CustomerTransactions").And.Contain("ACME")
            .And.Contain("SalesOrder").And.Contain("Invoice").And.Contain("CreditMemo").And.Contain("Payment")
            .And.Contain("ApplyCredit").And.Contain("Discount")
            .And.Contain("-100.00").And.Contain("-40.00").And.Contain("61.50").And.Contain("20.00")
            .And.Contain("1,350,000").And.NotContain("1,350,000.00");
    }

    [Fact, Trait("Id", "SD-UT-808")]
    public async Task Pdf_InKorean_WithoutRows_SaysSo()
    {
        var print = new CustomerTransactionPrint(new PrintCompany("Demo Trading", [], null, null), [],
            Report with { Rows = [] }, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("고객거래내역").And.Contain("조회된행이없습니다.");
    }
}
