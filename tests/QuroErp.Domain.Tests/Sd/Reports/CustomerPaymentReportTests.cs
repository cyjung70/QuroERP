using FluentAssertions;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Customer payment list rules (SD-BR-806, SD-UC-037).</summary>
public class CustomerPaymentReportTests
{
    private static readonly DateOnly Today = new(2026, 12, 9);

    [Fact, Trait("Id", "SD-UT-806"), Trait("Rule", "SD-BR-806")]
    public void Period_WithoutDates_IsThisMonth()
    {
        CustomerPaymentReport.Period(null, null, Today).Should().Be((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)));
    }

    [Fact, Trait("Id", "SD-UT-806"), Trait("Rule", "SD-BR-806")]
    public void Period_KeepsTheGivenDates_AndFillsAMissingEndFromTheOtherDatesMonth()
    {
        CustomerPaymentReport.Period(new(2026, 3, 5), new(2026, 4, 10), Today).Should().Be((new DateOnly(2026, 3, 5), new DateOnly(2026, 4, 10)));
        CustomerPaymentReport.Period(new(2026, 2, 10), null, Today).Should().Be((new DateOnly(2026, 2, 10), new DateOnly(2026, 2, 28)));
        CustomerPaymentReport.Period(null, new(2026, 5, 20), Today).Should().Be((new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 20)));
    }

    [Theory, Trait("Id", "SD-UT-806"), Trait("Id", "SD-UC-037-T02"), Trait("Rule", "SD-BR-806")]
    [InlineData(null, null), InlineData("  ", null), InlineData(" acme ", "ACME"), InlineData("Bl", "BL")]
    public void TheCustomerNameCondition_IsTheTrimmedStartInUpperCase(string? name, string? expected)
    {
        CustomerPaymentReport.NamePrefixOf(name).Should().Be(expected);
    }

    [Fact, Trait("Id", "SD-UT-806"), Trait("Id", "SD-UC-037-T03"), Trait("Rule", "SD-BR-806")]
    public void Lines_AreByCustomerAndReceiptNumber_WithMethodAndReferenceApart_AndATotalPerCurrency()
    {
        CustomerPayment[] payments =
        [
            new(1, 20, "BLUE MART", "CR2612000003", new(2026, 12, 3), "CHECK", "1001", null, "USD", 120m),
            new(2, 10, "ACME", "CR2612000002", new(2026, 12, 2), "COD CHECK", "2002", "late", "USD", 80.5m),
            new(3, 10, "ACME", "CR2612000001", new(2026, 12, 5), "CASH", null, null, "USD", 50m),
            new(4, 30, "ACME", "CR2612000004", new(2026, 12, 1), "WIRE", "W-1", null, "KRW", 10_000m),
        ];

        var result = CustomerPaymentReport.Lines(payments);

        // two customers with the same name stay apart, by id
        result.Rows.Select(r => r.Id).Should().Equal(3, 2, 4, 1);
        result.Rows.Single(r => r.Id == 2).Should().Match<CustomerPayment>(r => r.PayMethod == "COD CHECK" && r.RefNo == "2002");
        result.CurrencyTotals.Should().Equal(new CustomerPaymentTotal("KRW", 10_000m), new CustomerPaymentTotal("USD", 250.5m));
    }

    [Fact, Trait("Id", "SD-UT-806"), Trait("Rule", "SD-BR-806")]
    public void Lines_WithoutReceipts_HaveNoRowsAndNoTotals()
    {
        var result = CustomerPaymentReport.Lines([]);

        result.Rows.Should().BeEmpty();
        result.CurrencyTotals.Should().BeEmpty();
    }
}
