using FluentAssertions;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Customer center rules (SD-BR-812, SD-BR-308). Base currency USD.</summary>
public class CustomerCenterReportTests
{
    private static readonly CustomerCenterCustomer Alpha = Customer(1, "ALPHA TRADING", null);
    private static readonly CustomerCenterCustomer Beta = Customer(2, "BETA STORES", "KRW");
    private static readonly CustomerCenterCustomer Gamma = Customer(3, "GAMMA MART", null);

    [Fact, Trait("Id", "SD-UT-308"), Trait("Id", "SD-UC-046-T01"), Trait("Rule", "SD-BR-308")]
    public void AmtDue_IsTheSumOfTheBalances_CreditMemosIncluded_AndVoidOnesLeftOut()
    {
        CustomerCenterInvoice[] invoices =
        [
            new(1, "OP", 500m),
            new(1, "PA", 120.5m),
            new(1, "PA", -40m),
            new(1, "VO", 900m),
        ];

        var rows = CustomerCenterReport.Rows([Alpha], invoices, "USD", 200);

        rows.Single().AmtDue.Should().Be(580.5m);
    }

    [Fact, Trait("Id", "SD-UT-812"), Trait("Rule", "SD-BR-812")]
    public void CustomersShowByName_ACustomerWithNothingDue_ShowsWith0InItsOwnCurrency()
    {
        CustomerCenterInvoice[] invoices = [new(3, "OP", 10m), new(1, "OP", 50m), new(1, "PA", -50m)];

        var rows = CustomerCenterReport.Rows([Gamma, Beta, Alpha], invoices, "USD", 200);

        rows.Select(r => (r.Customer.CName, r.CurrencyCode, r.AmtDue)).Should().Equal(
            ("ALPHA TRADING", "USD", 0m), ("BETA STORES", "KRW", 0m), ("GAMMA MART", "USD", 10m));
    }

    [Fact, Trait("Id", "SD-UT-812"), Trait("Id", "SD-UC-046-T03"), Trait("Rule", "SD-BR-812")]
    public void TheRowLimit_IsOfCustomers_ByName()
    {
        var rows = CustomerCenterReport.Rows([Gamma, Beta, Alpha], [], "USD", 2);

        rows.Select(r => r.Customer.CName).Should().Equal("ALPHA TRADING", "BETA STORES");
    }

    [Theory, Trait("Id", "SD-UT-812"), Trait("Id", "SD-UC-046-T03"), Trait("Rule", "SD-BR-812")]
    [InlineData(null, 200)]
    [InlineData(0, 200)]
    [InlineData(-5, 200)]
    [InlineData(1, 1)]
    [InlineData(500, 500)]
    public void RowsOf_Is200_WithoutAPositiveNumber(int? rows, int expected) =>
        CustomerCenterReport.RowsOf(rows).Should().Be(expected);

    [Fact, Trait("Id", "SD-UT-812"), Trait("Rule", "SD-BR-812")]
    public void TheAddress_IsAddress1And2_OnOneLine()
    {
        CustomerCenterReport.AddressOf(Alpha with { Addr1 = "10 MAIN ST ", Addr2 = "SUITE 5" }).Should().Be("10 MAIN ST SUITE 5");
        CustomerCenterReport.AddressOf(Alpha with { Addr1 = null, Addr2 = "SUITE 5" }).Should().Be("SUITE 5");
        CustomerCenterReport.AddressOf(Alpha with { Addr1 = " ", Addr2 = null }).Should().BeNull();
    }

    private static CustomerCenterCustomer Customer(long id, string name, string? currency) =>
        new(id, name, currency, "555-0100", null, "KIM", "1 MAIN ST", null, "DALLAS", "TX", "75001", null, "LEE");
}
