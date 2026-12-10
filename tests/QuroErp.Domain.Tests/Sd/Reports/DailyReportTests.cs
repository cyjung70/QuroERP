using FluentAssertions;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Daily report rules (SD-UC-042): the day's five document types, the sales per customer and the receipts (SD-BR-810).</summary>
public class DailyReportTests
{
    private static readonly DailyTransaction[] Day =
    [
        new("CR", 31, "CR0000002", 20, "BETA STORES", "USD", 80m),
        new("PY", 41, "AP0000001", 7, "ACME SUPPLY", "USD", 300m),
        new("IV", 11, "DN0000002", 20, "BETA STORES", "USD", 200m),
        new("GR", 51, "GR0000001", 7, "ACME SUPPLY", "USD", 450m),
        new("CM", 12, "CM0000001", 10, "ALPHA TRADING", "USD", -30m),
        new("IV", 13, "DN0000001", 10, "ALPHA TRADING", "USD", 500m),
        new("IV", 14, "DN0000003", 10, "ALPHA TRADING", "KRW", 100_000m),
        new("CR", 32, "CR0000001", 10, "ALPHA TRADING", "USD", 150m),
        new("SO", 61, "SO0000001", 10, "ALPHA TRADING", "USD", 999m),
    ];

    [Fact, Trait("Id", "SD-UT-810"), Trait("Id", "SD-UC-042-T01"), Trait("Rule", "SD-BR-810")]
    public void Rows_AreTheFiveTypes_InvoiceCreditMemoGoodsReceiptPaymentReceipt_ThenByNumber()
    {
        var rows = DailyReport.Rows(Day);

        rows.Select(r => (r.TransType, r.TransNo)).Should().Equal(
            ("IV", "DN0000001"), ("IV", "DN0000002"), ("IV", "DN0000003"), ("CM", "CM0000001"), ("GR", "GR0000001"),
            ("PY", "AP0000001"), ("CR", "CR0000001"), ("CR", "CR0000002"));
        rows.Select(r => r.TransType).Distinct().Should().Equal(DailyTransactionType.All);
    }

    [Fact, Trait("Id", "SD-UT-810"), Trait("Id", "SD-UC-042-T03"), Trait("Rule", "SD-BR-810")]
    public void SalesByCustomer_SumsTheInvoicesAndCreditMemos_PerCustomerAndCurrency()
    {
        var sales = DailyReport.SalesByCustomer(Day);

        sales.Should().Equal(
            new DailySales(10, "ALPHA TRADING", "KRW", 100_000m, 0m),
            new DailySales(10, "ALPHA TRADING", "USD", 500m, -30m),
            new DailySales(20, "BETA STORES", "USD", 200m, 0m));
        sales[1].SalesAmt.Should().Be(470m);
    }

    [Fact, Trait("Id", "SD-UT-810"), Trait("Id", "SD-UC-042-T03"), Trait("Rule", "SD-BR-810")]
    public void Receipts_AreTheDaysReceiptsByNumber()
    {
        DailyReport.Receipts(Day).Select(r => (r.TransNo, r.PartnerName, r.Amount)).Should().Equal(
            ("CR0000001", "ALPHA TRADING", 150m), ("CR0000002", "BETA STORES", 80m));
    }

    [Fact, Trait("Id", "SD-UT-810"), Trait("Rule", "SD-BR-810")]
    public void ADayWithoutDocuments_GivesNoRows()
    {
        DailyReport.Rows([]).Should().BeEmpty();
        DailyReport.SalesByCustomer([]).Should().BeEmpty();
        DailyReport.Receipts([]).Should().BeEmpty();
    }
}
