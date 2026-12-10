using System.Globalization;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Infrastructure.Reports.Mm;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The vendor transaction report (MM-UC-027) as PDF with real Chromium: the vendor and period, the screen's rows with their type
/// names, a Debit Memo negative, each amount with its currency's decimals (MM-BR-976, BC-BR-421).
/// </summary>
public class VendorTransactionDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly VendorTransactionReportDto Report = new(
        10, "ACME SUPPLY", new DateOnly(2026, 8, 10), new DateOnly(2026, 12, 8),
        [
            new("PY", 5, "CP2611000001", new DateOnly(2026, 11, 30), 900m, "USD"),
            new("VR", 4, "VI2611000002", new DateOnly(2026, 11, 20), -100m, "USD"),
            new("SI", 3, "VI2611000001", new DateOnly(2026, 11, 5), 1000m, "USD"),
            new("GR", 2, "GR2611000001", new DateOnly(2026, 11, 5), 1_350_000m, "KRW"),
            new("PO", 1, "PO2611000001", new DateOnly(2026, 11, 2), 1000m, "USD"),
        ]);

    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private VendorTransactionDocument Document => new(fixture.Renderer);

    [Fact, Trait("Id", "MM-UT-976"), Trait("Id", "MM-UC-027-T01"), Trait("Rule", "MM-BR-976")]
    public async Task Pdf_ShowsTheFiveTypes_TheDebitMemoNegative_InEnglish()
    {
        var print = new VendorTransactionPrint(new PrintCompany("Demo Trading", [], null, null),
            [new("Print.VendorTransaction.VName", "ACME SUPPLY"), new("Print.VendorTransaction.FromDt", "8/10/2026")], Report, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("VendorTransactions").And.Contain("ACMESUPPLY")
            .And.Contain("PurchaseOrder").And.Contain("GoodsReceipt").And.Contain("SupplierInvoice").And.Contain("VendorReturn")
            .And.Contain("Payment").And.Contain("-100.00").And.Contain("1,350,000").And.NotContain("1,350,000.00");
    }

    [Fact, Trait("Id", "MM-UT-976")]
    public async Task Pdf_InKorean_WithoutRows_SaysSo()
    {
        var print = new VendorTransactionPrint(new PrintCompany("Demo Trading", [], null, null), [],
            Report with { Rows = [] }, Decimals);

        var pdf = await Document.PdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("공급자거래내역").And.Contain("조회된행이없습니다.");
    }
}
