using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Infrastructure.Reports.Mm;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The vendor balance report (MM-UC-016, MM-UC-023) as PDF with real Chromium: the screen's rows, a total per currency with its
/// own decimals and the base total (MM-BR-981), and the detail with the running balance (MM-BR-975).
/// </summary>
public class VendorBalanceDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly VendorBalanceReportDto<VendorBalanceRowDto> Summary = new(
        new DateOnly(2026, 8, 7), new DateOnly(2026, 12, 5), "USD",
        [new(10, "ACME PARTS", "KRW", 1_350_000m), new(10, "ACME PARTS", "USD", 320m)],
        [new("KRW", new(1_350_000m, 0m, 1_350_000m)), new("USD", new(480m, 160m, 320m))], new(1479m, 160m, 1319m));

    private static readonly VendorBalanceReportDto<VendorBalanceDetailRowDto> Detail = new(
        new DateOnly(2026, 8, 7), new DateOnly(2026, 12, 5), "USD",
        [
            new(1, 10, "ACME PARTS", "INV", new DateOnly(2026, 11, 1), "VI2611000001", "AP-1", new DateOnly(2026, 12, 1), "USD",
                new(500m, 160m, 340m), 340m),
            new(4, 10, "ACME PARTS", "DM", new DateOnly(2026, 11, 10), "VI2611000004", "AP-4", new DateOnly(2026, 11, 10), "USD",
                new(-20m, 0m, -20m), 320m),
        ],
        [new("USD", new(480m, 160m, 320m))], new(480m, 160m, 320m));

    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private VendorBalanceDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "MM-UT-978"), Trait("Id", "MM-UT-981"), Trait("Rule", "MM-BR-981")]
    public async Task Pdf_HasAVendorRowPerCurrency_ACurrencyTotalEach_AndTheBaseTotal()
    {
        var print = new VendorBalancePrint(
            new PrintCompany("Demo Trading", [], null, null), [new("Print.VendorBalance.Period", "8/7/2026 – 12/5/2026")], Summary, null,
            Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("VendorBalance").And.Contain("ACMEPARTS").And.Contain("TotalKRW").And.Contain("1,350,000")
            .And.NotContain("1,350,000.00").And.Contain("TotalUSD").And.Contain("320.00")
            .And.Contain("Totalinbasecurrency(USD)").And.Contain("1,319.00");
    }

    [Fact, Trait("Id", "MM-UT-975"), Trait("Id", "MM-UC-023-T04")]
    public async Task Pdf_OfTheDetail_ShowsEachInvoice_ADebitMemoNegative_AndTheRunningBalance()
    {
        var print = new VendorBalancePrint(new PrintCompany("Demo Trading", [], null, null), [], null, Detail, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("공급자잔액상세").And.Contain("VI2611000001").And.Contain("AP-4").And.Contain("DebitMemo")
            .And.Contain("-20.00").And.Contain("누계잔액").And.Contain("USD합계").And.Contain("320.00");
    }
}
