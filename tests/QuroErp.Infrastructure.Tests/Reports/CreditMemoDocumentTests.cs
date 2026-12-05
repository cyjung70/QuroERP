using System.Globalization;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.CreditMemos;
using QuroErp.Application.Sd.SalesInvoices;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Sd.CreditMemos;
using QuroErp.Contracts.Sd.SalesInvoices;
using QuroErp.Infrastructure.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>Credit Memo (print-documents.md "credit-memo") and the KR amended tax invoice (SD-BR-232) as PDF with real Chromium.</summary>
public class CreditMemoDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly PrintCompany Company = new("Quro Trading", ["1 Market St"], "555-0000", "office@example.com");

    private static readonly CreditMemoDto Memo = new(
        901, "CM2611000007", "OP", 801, "Blue River Market", "9 Lake Rd", null, "Dallas", "TX", "USA", "75001", new DateOnly(2026, 11, 12),
        "USD", 1m, "DEMO_A", "Price corrected", [false, true, false, false, false, false, false, true], 230m, 20m, 250m, 250m, 250m, false, false,
        null,
        [
            new CreditMemoLineDto(9302, 2, 12, "FRT", "Freight", "EA", 1m, 30m, 30m, null, 2, 30m, 0m),
            new CreditMemoLineDto(9301, 1, 11, "BOLT", "Hex Bolt", "EA", 2m, 100m, 200m, 100m, 1, 200m, 20m),
        ],
        DateTimeOffset.UnixEpoch);

    [Fact, Trait("Id", "SD-UT-208")]
    public async Task CreditMemo_HasBillToReasonsLinesInOrderAndPositiveTotals()
    {
        var print = new CreditMemoPrint(Company, new SalesOrderPrintParty("Blue River Market", ["9 Lake Rd"], null), Memo, 2, 2, 2);
        var document = new CreditMemoDocument(fixture.Renderer, new PrintTemplateResolver(Path.GetTempPath()), NullLogger<CreditMemoDocument>.Instance);

        var text = Text(await document.CreditMemoPdfAsync(print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None));

        text.Should().Contain("CreditMemo").And.Contain("CM2611000007").And.Contain("BlueRiverMarket").And.Contain("PriceAdjustment,Exchange")
            .And.Contain("Subtotal230.00").And.Contain("Tax20.00").And.Contain("CreditTotal(USD)250.00").And.Contain("Pricecorrected")
            .And.NotContain("-250.00");
        text.IndexOf("HexBolt", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("Freight", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "SD-UT-232")]
    public async Task AmendedTaxInvoice_HasItsTitleTheOriginalInvoiceAndNegativeAmounts()
    {
        var invoice = new SalesInvoiceDto(
            901, "CM2611000007", "OP", string.Empty, 801, "Blue River Market", null, null, new DateOnly(2026, 11, 12), null, 0, "KRW", 1m, null,
            null, null, null, null, null, null, null, null, null, null, null, null, null, null, -100000m, -10000m, -110000m, -110000m, -110000m,
            0m, 0m, 0m, null, null,
            [
                new SalesInvoiceLineDto(
                    9301, 1, 11, "BOLT", "Hex Bolt", "EA", 0, null, null, null, -1m, 100000m, -100000m, null, 0m, null, 1, -100000m, -10000m, null,
                    null, null, null, null, null, 0m, 0m, 0m),
            ],
            [], DateTimeOffset.UnixEpoch);
        var print = new TaxInvoicePrint(
            Company, new TaxInvoiceParty("111-22-33333", "Quro Trading", "Demo CEO", "1 Market St", "Wholesale", "Hardware"),
            new TaxInvoiceParty("444-55-66666", "Blue River Market", "Demo Buyer", "9 Lake Rd", "Retail", "Tools"), invoice, 0, 0,
            Amended: true, OriginalDnNo: "DN2611000003");
        var document = new SalesInvoiceDocument(fixture.Renderer, new PrintTemplateResolver(Path.GetTempPath()), NullLogger<SalesInvoiceDocument>.Instance);

        var text = Text(await document.TaxInvoicePdfAsync(print, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None));

        text.Should().Contain("수정세금계산서").And.Contain("당초송장번호").And.Contain("DN2611000003").And.Contain("-100,000").And.Contain("-10,000")
            .And.Contain("-110,000");
    }

    private static string Text(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Concat(string.Concat(document.GetPages().Select(p => p.Text)).Where(c => !char.IsWhiteSpace(c)));
    }
}
