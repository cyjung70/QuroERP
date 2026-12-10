using FluentAssertions;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Customer transaction report rules (SD-BR-808).</summary>
public class CustomerTransactionReportTests
{
    private static readonly DateOnly Today = new(2026, 12, 9);

    private static CustomerTransaction So(long id, string no, DateOnly day, decimal amount) =>
        new("SO", id, no, day, "USD", amount, null, null, null, null, null, false);

    private static CustomerTransaction Invoice(string type, long id, string no, DateOnly day, decimal amount, decimal balance, bool isVoid = false) =>
        new(type, id, no, day, "USD", null, amount, null, balance, null, null, isVoid);

    private static CustomerTransaction Receipt(long id, string no, DateOnly day, decimal amount, decimal credit, decimal discount) =>
        new("CR", id, no, day, "USD", null, null, amount, null, credit, discount, false);

    [Fact, Trait("Id", "SD-UT-808"), Trait("Rule", "SD-BR-808")]
    public void Period_WithoutDates_IsTheLast120Days()
    {
        CustomerTransactionReport.Period(null, null, Today).Should().Be((new DateOnly(2026, 8, 11), Today));
        CustomerTransactionReport.Period(null, new DateOnly(2026, 12, 31), Today).Should().Be((new DateOnly(2026, 9, 2), new DateOnly(2026, 12, 31)));
        CustomerTransactionReport.Period(new DateOnly(2026, 10, 1), null, Today).Should().Be((new DateOnly(2026, 10, 1), Today));
    }

    [Fact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T01"), Trait("Rule", "SD-BR-808")]
    public void Order_IsByDate_ThenTheBusinessFlow_ThenTheNumber()
    {
        CustomerTransaction[] documents =
        [
            Receipt(1, "CR2611000001", new(2026, 11, 5), 300m, 0m, 0m),
            So(2, "SO2611000002", new(2026, 11, 1), 20m),
            Invoice("CM", 3, "DN000003", new(2026, 11, 5), -50m, -50m),
            Invoice("IV", 4, "DN000002", new(2026, 11, 5), 1000m, 700m),
            So(5, "SO2611000001", new(2026, 11, 1), 1000m),
            So(6, "SO2611000003", new(2026, 11, 7), 5m),
        ];

        CustomerTransactionReport.Order(documents).Select(d => d.TransNo).Should().Equal(
            "SO2611000001", "SO2611000002", "DN000002", "DN000003", "CR2611000001", "SO2611000003");
    }

    [Fact, Trait("Id", "SD-UT-808"), Trait("Rule", "SD-BR-808")]
    public void AVoidInvoice_ShowsZero_AndACreditMemo_IsNegative_HoweverItIsStored()
    {
        CustomerTransaction[] documents =
        [
            Invoice("IV", 1, "DN000001", new(2026, 11, 5), 1000m, 1000m, isVoid: true),
            Invoice("CM", 2, "DN000002", new(2026, 11, 6), 100m, 40m),
            Invoice("IV", 3, "DN000003", new(2026, 11, 7), 500m, 200m),
        ];

        CustomerTransactionReport.Order(documents).Select(d => (d.TransNo, d.InvoiceAmt, d.BalAmt)).Should().Equal(
            ("DN000001", 0m, 0m), ("DN000002", -100m, -40m), ("DN000003", 500m, 200m));
    }

    [Fact, Trait("Id", "SD-UT-808"), Trait("Id", "SD-UC-040-T02"), Trait("Rule", "SD-BR-808")]
    public void AReceipt_KeepsItsAmount_AppliedCredit_AndDiscount()
    {
        var row = CustomerTransactionReport.Order([Receipt(1, "CR2611000001", new(2026, 11, 5), 300m, 60m, 20m)]).Single();

        row.PaymentAmt.Should().Be(300m);
        row.ApplyCreditAmt.Should().Be(60m);
        row.DcAmt.Should().Be(20m);
        row.InvoiceAmt.Should().BeNull();
        row.BalAmt.Should().BeNull();
    }
}
