using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The customer statement report (SD-UC-038, SD-UC-039) as PDF with real Chromium: the list with a total per currency with its own
/// decimals and the base total (SD-BR-821), and the statements one customer per page (SD-BR-807).
/// </summary>
public class CustomerStatementDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly DateOnly From = new(2026, 11, 1);
    private static readonly DateOnly To = new(2026, 12, 5);
    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private static readonly CustomerStatementReportDto Summary = new(
        From, To, "USD",
        [new(10, "ALPHA TRADING", "KRW", 1_350_000m), new(10, "ALPHA TRADING", "USD", 340m)],
        [new("KRW", Closing(1_350_000m)), new("USD", Closing(340m))], Closing(1_339m));

    private static readonly CustomerStatementDetailDto Detail = new(
        From, To, "USD",
        [
            new(10, "ALPHA TRADING", "USD", new(500m, 0m, 150m, 10m, 0m, 160m, 340m), new(0m, 0m, 340m, 0m, 0m),
            [
                new("RC", new(2026, 11, 20), "RC0000001", "DN0000012", null, 0m, null, 150m, 10m, 0m, 160m, 340m, "CHECK", "1001"),
            ]),
            new(20, "BETA STORES", "USD", new(0m, 30m, 0m, 0m, -60m, -60m, 90m), new(90m, 0m, 0m, 0m, 0m),
            [
                new("IV", new(2026, 11, 20), "DN0000013", "DN0000013", new DateOnly(2026, 12, 20), 30m, 30m, 0m, 0m, 0m, 0m, 30m, null, null),
                new("CU", new(2026, 11, 25), "DN0000099", "CM2611000001", null, 0m, null, 0m, 0m, -60m, -60m, 90m, null, null),
            ]),
        ],
        [new("USD", new(500m, 30m, 150m, 10m, -60m, 100m, 430m))], new(500m, 30m, 150m, 10m, -60m, 100m, 430m));

    private CustomerStatementDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public async Task Pdf_HasACurrencyTotalEach_WithItsDecimals_AndTheBaseTotal()
    {
        var print = new CustomerStatementPrint(
            new PrintCompany("Demo Trading", [], null, null), [new("Print.CustomerStatement.ToDt", "12/5/2026")], Summary, null, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("CustomerStatement").And.Contain("AmtDue").And.Contain("TotalKRW").And.Contain("1,350,000")
            .And.NotContain("1,350,000.00").And.Contain("TotalUSD").And.Contain("340.00").And.Contain("Totalinbasecurrency(USD)")
            .And.Contain("1,339.00");
    }

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UC-038-T02"), Trait("Id", "SD-UC-039-T03"), Trait("Rule", "SD-BR-807")]
    public async Task Pdf_OfTheStatements_PrintsEachCustomerOnItsOwnPage()
    {
        var print = new CustomerStatementPrint(new PrintCompany("Demo Trading", [], null, null), [], null, Detail, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var pages = document.GetPages().Select(p => p.Text.Replace(" ", "", StringComparison.Ordinal)).ToList();
        pages.Should().HaveCount(3, "one page per customer, then the totals");
        pages[0].Should().Contain("고객거래명세상세").And.Contain("ALPHATRADING").And.Contain("전기이월잔액").And.Contain("500.00")
            .And.Contain("RC0000001").And.Contain("CHECK").And.Contain("기말잔액").And.NotContain("BETASTORES");
        pages[1].Should().Contain("BETASTORES").And.Contain("DN0000013").And.Contain("Credit사용").And.Contain("-60.00")
            .And.Contain("90.00").And.NotContain("ALPHATRADING");
        pages[2].Should().Contain("USD합계").And.Contain("430.00").And.Contain("기준통화합계(USD)");
    }

    private static CustomerStatementAmountsDto Closing(decimal amount) => new(0m, 0m, 0m, 0m, 0m, 0m, amount);
}
