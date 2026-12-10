using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The open balance report (SD-UC-041) as PDF with real Chromium: the customer, the screen's rows with payment, discount and applied
/// credit, a total per currency with its own decimals and the base total (SD-BR-809, SD-BR-821).
/// </summary>
public class OpenBalanceDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly OpenBalanceAmountsDto Invoice = new(500m, 150m, 10m, 0m, 340m);
    private static readonly OpenBalanceAmountsDto Memo = new(-20m, 0m, 0m, 0m, -20m);
    private static readonly OpenBalanceAmountsDto Krw = new(1_350_000m, 0m, 0m, 0m, 1_350_000m);

    private static readonly OpenBalanceReportDto Report = new(
        10, "ALPHA TRADING", "USD",
        [
            new(3, "IV", "DN0000003", new DateOnly(2026, 11, 1), "KRW", Krw),
            new(1, "IV", "DN0000001", new DateOnly(2026, 10, 2), "USD", Invoice),
            new(2, "CM", "CM2611000001", new DateOnly(2026, 11, 15), "USD", Memo),
        ],
        [new("KRW", Krw), new("USD", new(480m, 150m, 10m, 0m, 320m))], new(1479m, 150m, 10m, 0m, 1319m));

    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private OpenBalanceDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-809"), Trait("Id", "SD-UT-821"), Trait("Id", "SD-UC-041-T02"), Trait("Rule", "SD-BR-809")]
    public async Task Pdf_HasTheCustomer_TheColumns_ACurrencyTotalEach_AndTheBaseTotal()
    {
        var print = new OpenBalancePrint(
            new PrintCompany("Demo Trading", [], null, null), [new("Print.OpenBalance.Customer", "ALPHA TRADING")], Report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("OpenBalance").And.Contain("ALPHATRADING").And.Contain("Payment").And.Contain("Discount")
            .And.Contain("ApplyCredit").And.Contain("CreditMemo").And.Contain("CM2611000001").And.Contain("-20.00")
            .And.Contain("TotalKRW").And.Contain("1,350,000").And.NotContain("1,350,000.00")
            .And.Contain("TotalUSD").And.Contain("320.00").And.Contain("Totalinbasecurrency(USD)").And.Contain("1,319.00");
    }

    [Fact, Trait("Id", "SD-UT-809")]
    public async Task Pdf_InKorean_WithoutRows_SaysSo()
    {
        var print = new OpenBalancePrint(new PrintCompany("Demo Trading", [], null, null), [],
            Report with { Rows = [], CurrencyTotals = [], BaseTotal = new(0m, 0m, 0m, 0m, 0m) }, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("미결잔액").And.Contain("조회된행이없습니다.");
    }
}
