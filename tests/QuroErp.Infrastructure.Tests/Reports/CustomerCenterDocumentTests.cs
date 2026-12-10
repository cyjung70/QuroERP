using System.Globalization;
using ClosedXML.Excel;
using FluentAssertions;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Infrastructure.Reports;
using QuroErp.Infrastructure.Reports.Sd;
using UglyToad.PdfPig;

namespace QuroErp.Infrastructure.Tests.Reports;

/// <summary>
/// The customer center (SD-UC-046) as PDF with real Chromium and as XLSX: the conditions and the screen's rows and columns, each
/// amount with its currency's decimals (SD-BR-812, BC-BR-421).
/// </summary>
public class CustomerCenterDocumentTests(PdfRendererFixture fixture) : IClassFixture<PdfRendererFixture>
{
    private static readonly IReadOnlyList<CustomerCenterRowDto> Rows =
    [
        new(1, "ALPHA TRADING", "USD", 460m, "214-555-0100", "214-555-0199", "KIM", "10 ELM ST SUITE 5", "DALLAS", "TX", "75001",
            "214-555-0111", "LEE"),
        new(2, "BETA STORES", "KRW", 1_350_000m, "02-555-0100", null, null, "SEOUL", null, null, "04524", null, null),
    ];

    private static readonly IReadOnlyDictionary<string, int> Decimals = new Dictionary<string, int> { ["USD"] = 2, ["KRW"] = 0 };

    private static readonly CustomerCenterPrint Print = new(
        new PrintCompany("Demo Trading", [], null, null),
        [new("Print.CustomerCenter.CName", "AL"), new("Print.CustomerCenter.ValidFlag", "Print.CustomerCenter.ValidFlag.Y", ValueIsKey: true)],
        Rows, Decimals);

    private CustomerCenterDocument Document => new(fixture.Renderer, new ExcelWriter());

    // SD-UC-046-T04: the sheet's columns are the screen's (sd.report-customer-center.list), in its order
    [Fact, Trait("Id", "SD-UT-812"), Trait("Id", "SD-UC-046-T04"), Trait("Rule", "SD-BR-812")]
    public void Excel_HasTheScreensColumns_AndOneRowPerCustomer()
    {
        using var workbook = new XLWorkbook(new MemoryStream(Document.Excel(Print, new CultureInfo("en"))));

        var sheet = workbook.Worksheets.Single();
        sheet.Name.Should().Be("Customer Center");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Customer Name" && r.Cell(2).GetString() == "Amt Due");
        Enumerable.Range(1, 11).Select(i => header.Cell(i).GetString()).Should().Equal(
            "Customer Name", "Amt Due", "Phone1", "Phone2", "Rep.", "Address", "City", "State", "Zip", "Fax", "Contact");
        sheet.RowsUsed().Where(r => r.RowNumber() > header.RowNumber())
            .Select(r => (r.Cell(1).GetString(), r.Cell(2).GetValue<decimal>(), r.Cell(6).GetString(), r.Cell(11).GetString()))
            .Should().Equal(("ALPHA TRADING", 460m, "10 ELM ST SUITE 5", "LEE"), ("BETA STORES", 1_350_000m, "SEOUL", ""));
        sheet.RowsUsed().Any(r => r.Cell(1).GetString() == "Active" && r.Cell(2).GetString() == "Used").Should().BeTrue();
    }

    [Fact, Trait("Id", "SD-UT-812"), Trait("Rule", "SD-BR-812")]
    public async Task Pdf_HasTheConditions_AndEachCustomersAmountDue()
    {
        var pdf = await Document.PdfAsync(Print, PrintPaper.Letter, new CultureInfo("en"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("CustomerCenter").And.Contain("ActiveUsed").And.Contain("ALPHATRADING").And.Contain("BETASTORES")
            .And.Contain("1,350,000").And.NotContain("1,350,000.00").And.Contain("460.00").And.Contain("AmtDue").And.Contain("214-555-0100");
        text.IndexOf("ALPHA", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("BETA", StringComparison.Ordinal));
    }

    [Fact, Trait("Id", "SD-UT-812")]
    public async Task Pdf_WithoutRows_SaysSo_InKorean()
    {
        var pdf = await Document.PdfAsync(Print with { Rows = [] }, PrintPaper.A4, new CultureInfo("ko"), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var text = string.Concat(document.GetPages().Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal);
        text.Should().Contain("고객센터").And.Contain("조회된행이없습니다.");
    }
}
