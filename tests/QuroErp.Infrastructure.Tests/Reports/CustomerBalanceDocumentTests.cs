using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The customer balance report (SD-UC-035, SD-UC-036) as PDF with real Chromium: the screen's rows, a total per currency with its own
/// decimals and the base total (SD-BR-805, SD-BR-821).
/// </summary>
public class CustomerBalanceDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly CustomerBalanceAmountsDto Usd = new(500m, 150m, 10m, 0m, 340m);
    private static readonly CustomerBalanceAmountsDto Krw = new(1_350_000m, 0m, 0m, 0m, 1_350_000m);

    private static readonly CustomerBalanceReportDto<CustomerBalanceRowDto> Summary = new(
        new DateOnly(2026, 12, 5), "USD",
        [new(10, "ALPHA TRADING", "KRW", Krw), new(10, "ALPHA TRADING", "USD", Usd)],
        [new("KRW", Krw), new("USD", Usd)], new(1499m, 150m, 10m, 0m, 1339m));

    private static readonly CustomerBalanceReportDto<CustomerBalanceDetailRowDto> Detail = new(
        new DateOnly(2026, 12, 5), "USD",
        [
            new(1, 10, "ALPHA TRADING", "IV", "DN0000012", new DateOnly(2026, 10, 1), "USD", Usd, 340m),
            new(2, 10, "ALPHA TRADING", "CM", "CM2611000001", new DateOnly(2026, 11, 15), "USD", new(-100m, 0m, 0m, -60m, -40m), 300m),
        ],
        [new("USD", new(400m, 150m, 10m, -60m, 300m))], new(400m, 150m, 10m, -60m, 300m));

    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private CustomerBalanceDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public async Task Pdf_HasACurrencyTotalEach_WithItsDecimals_AndTheBaseTotal()
    {
        var print = new CustomerBalancePrint(
            new PrintCompany("Demo Trading", [], null, null), [new("Print.CustomerBalance.ToDt", "12/5/2026")], Summary, null, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("CustomerBalance").And.Contain("AmtDue").And.Contain("TotalKRW").And.Contain("1,350,000")
            .And.NotContain("1,350,000.00").And.Contain("TotalUSD").And.Contain("340.00").And.Contain("Totalinbasecurrency(USD)")
            .And.Contain("1,339.00");
    }

    [Fact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UC-036-T01")]
    public async Task Pdf_OfTheDetail_ShowsEachDocument_TheRunningBalance_AndACreditMemoNegative()
    {
        var print = new CustomerBalancePrint(new PrintCompany("Demo Trading", [], null, null), [], null, Detail, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("고객잔액상세").And.Contain("누계잔액").And.Contain("DN0000012").And.Contain("CM2611000001")
            .And.Contain("-40.00").And.Contain("-60.00").And.Contain("USD합계").And.Contain("300.00");
    }
}
