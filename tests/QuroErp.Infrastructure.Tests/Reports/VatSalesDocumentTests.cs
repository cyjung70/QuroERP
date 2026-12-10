using System.Globalization;
using System.Text;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Sd.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The KR sales VAT report (SD-UC-050) as PDF with real Chromium, and its tax invoices as CSV: the tax kinds split into businesses
/// and individuals, a Credit Memo negative, the business customer tax invoices and the totals in the base currency (SD-BR-983,
/// SD-BR-984).
/// </summary>
public class VatSalesDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly VatSalesReportDto Report = new(
        new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31), "KRW",
        [
            new(1, "HEAD OFFICE", "1018204207", "VAT_STANDARD", new(170_000m, 17_000m, 130_000m, 13_000m, 40_000m, 4_000m)),
            new(1, "HEAD OFFICE", "1018204207", "VAT_ZERO", new(80_000m, 0m, 80_000m, 0m, 0m, 0m)),
            new(1, "HEAD OFFICE", "1018204207", "VAT_EXEMPT", new(30_000m, 0m, 30_000m, 0m, 0m, 0m)),
        ],
        new(280_000m, 17_000m, 240_000m, 13_000m, 40_000m, 4_000m),
        [
            new(1, "HEAD OFFICE", 10, "1234567891", "ALPHA TRADING", 2, 130_000m, 13_000m),
            new(1, "HEAD OFFICE", 20, "2208123459", "BETA EXPORT", 1, -50_000m, -5_000m),
        ],
        new(3, 80_000m, 8_000m));

    private VatSalesDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "SD-UT-983"), Trait("Id", "SD-UC-050-T01"), Trait("Id", "SD-UC-050-T02"), Trait("Rule", "SD-BR-983")]
    public async Task Pdf_HasTheKindsSplitByParty_AndTheCustomers_InKorean()
    {
        var print = new VatSalesPrint(new PrintCompany("Demo Trading", [], null, null), [new("Print.VatSales.Period", "2026-10-01 ~ 2026-12-31")], Report, 0);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("매출부가세집계").And.Contain("과세").And.Contain("영세율").And.Contain("면세")
            .And.Contain("사업자공급가액").And.Contain("개인세액").And.Contain("4,000").And.Contain("280,000")
            .And.Contain("거래처별매출세금계산서합계").And.Contain("1234567891").And.Contain("-50,000").And.NotContain("130,000.00");
    }

    [Fact, Trait("Id", "SD-UT-983")]
    public async Task Pdf_InEnglish_UsesTheEnglishTitles()
    {
        var print = new VatSalesPrint(new PrintCompany("Demo Trading", [], null, null), [], Report, 0);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("SalesVATSummary").And.Contain("Taxable").And.Contain("ZeroRate").And.Contain("IndividualTax");
    }

    [Fact, Trait("Id", "SD-UT-984"), Trait("Id", "SD-UC-050-T03"), Trait("Rule", "SD-BR-984")]
    public void Csv_HasARowPerTaxInvoice_QuotedWhenNeeded_WithAByteOrderMark()
    {
        VatSalesTaxInvoice[] invoices =
        [
            new(1, new DateOnly(2026, 10, 5), "IV0001", 1, "HEAD OFFICE", 10, "1234567891", "ALPHA TRADING", "KIM", 150_000m, 15_000m, "WIDGET A", 2),
            new(2, new DateOnly(2026, 10, 20), "CM0002", 1, "HEAD OFFICE", 20, null, "BETA, \"EXPORT\"", null, -20_000m, -2_000m, "=PUMP", 0),
        ];

        var bytes = Document.Csv(invoices, new CultureInfo("en"));

        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        Encoding.UTF8.GetString(bytes[3..]).Should().Be(
            "Issue Date,Invoice No.,Business Reg. No.,Customer Name,Representative,Supply Amount,Tax,Items\r\n"
            + "2026-10-05,IV0001,1234567891,ALPHA TRADING,KIM,150000,15000,WIDGET A and 2 more\r\n"
            + "2026-10-20,CM0002,,\"BETA, \"\"EXPORT\"\"\",,-20000,-2000,'=PUMP\r\n");
    }
}
