using System.Globalization;
using System.Text;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Infrastructure.Reports.Mm;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The KR purchase VAT report (MM-UC-029) as PDF with real Chromium, and its vendor rows as CSV: the tax kinds with the deductible
/// split, a Debit Memo negative, the vendor tax invoices and the totals in the base currency (MM-BR-982).
/// </summary>
public class VatPurchaseDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly VatPurchaseReportDto Report = new(
        new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31), "KRW",
        [
            new(1, "HEAD OFFICE", "1018204207", "VAT_STANDARD", new(120_000m, 12_000m, 8_000m, 4_000m)),
            new(1, "HEAD OFFICE", "1018204207", "VAT_ZERO", new(50_000m, 0m, 0m, 0m)),
            new(1, "HEAD OFFICE", "1018204207", "VAT_EXEMPT", new(30_000m, 0m, 0m, 0m)),
        ],
        new(200_000m, 12_000m, 8_000m, 4_000m),
        [
            new(1, "HEAD OFFICE", 10, "1234567891", "ALPHA SUPPLY", 2, 120_000m, 12_000m),
            new(1, "HEAD OFFICE", 20, null, "BETA, \"PARTS\"", 1, -50_000m, -5_000m),
        ],
        new(3, 70_000m, 7_000m));

    private VatPurchaseDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "MM-UT-982"), Trait("Id", "MM-UC-029-T02"), Trait("Rule", "MM-BR-982")]
    public async Task Pdf_HasTheKindsWithTheDeductibleSplit_AndTheVendors_InKorean()
    {
        var print = new VatPurchasePrint(new PrintCompany("Demo Trading", [], null, null), [new("Print.VatPurchase.Period", "2026-10-01 ~ 2026-12-31")], Report, 0);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("매입부가세집계").And.Contain("과세").And.Contain("영세율").And.Contain("면세")
            .And.Contain("공제세액").And.Contain("불공제세액").And.Contain("4,000").And.Contain("200,000")
            .And.Contain("거래처별매입세금계산서합계").And.Contain("1234567891").And.Contain("-50,000").And.NotContain("120,000.00");
    }

    [Fact, Trait("Id", "MM-UT-982")]
    public async Task Pdf_InEnglish_UsesTheEnglishTitles()
    {
        var print = new VatPurchasePrint(new PrintCompany("Demo Trading", [], null, null), [], Report, 0);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("PurchaseVATSummary").And.Contain("Taxable").And.Contain("ZeroRate").And.Contain("Non-deductibleTax");
    }

    [Fact, Trait("Id", "MM-UT-982"), Trait("Rule", "MM-BR-982")]
    public void Csv_HasTheVendorRows_QuotedWhenNeeded_WithAByteOrderMark()
    {
        var bytes = Document.Csv(Report, new CultureInfo("en"));

        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        Encoding.UTF8.GetString(bytes[3..]).Should().Be(
            "Business Place,Business Reg. No.,Vendor Name,Count,Supply Amount,Tax\r\n"
            + "HEAD OFFICE,1234567891,ALPHA SUPPLY,2,120000,12000\r\n"
            + "HEAD OFFICE,,\"BETA, \"\"PARTS\"\"\",1,-50000,-5000\r\n");
    }
}
