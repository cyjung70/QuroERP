using FluentAssertions;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Customer list rules (SD-BR-813, SD-BR-308). Base currency USD.</summary>
public class CustomerListReportTests
{
    private static readonly CustomerListCustomer Alpha = Customer(1, "ALPHA TRADING", null);
    private static readonly CustomerListCustomer Beta = Customer(2, "BETA STORES", "KRW");
    private static readonly CustomerListCustomer Gamma = Customer(3, "GAMMA MART", null);

    [Fact, Trait("Id", "SD-UT-308"), Trait("Id", "SD-UC-047-T01"), Trait("Rule", "SD-BR-308")]
    public void AmtDue_IsTheSumOfTheBalances_CreditMemosIncluded_AndVoidOnesLeftOut()
    {
        CustomerListInvoice[] invoices =
        [
            new(1, "OP", 500m),
            new(1, "PA", 120.5m),
            new(1, "PA", -40m),
            new(1, "VO", 900m),
        ];

        var rows = CustomerListReport.Rows([Alpha], invoices, "USD", 200);

        rows.Single().AmtDue.Should().Be(580.5m);
    }

    [Fact, Trait("Id", "SD-UT-813"), Trait("Rule", "SD-BR-813")]
    public void CustomersShowByName_ACustomerWithNothingDue_ShowsWith0InItsOwnCurrency()
    {
        CustomerListInvoice[] invoices = [new(3, "OP", 10m), new(1, "OP", 50m), new(1, "PA", -50m)];

        var rows = CustomerListReport.Rows([Gamma, Beta, Alpha], invoices, "USD", 200);

        rows.Select(r => (r.Customer.CName, r.CurrencyCode, r.AmtDue)).Should().Equal(
            ("ALPHA TRADING", "USD", 0m), ("BETA STORES", "KRW", 0m), ("GAMMA MART", "USD", 10m));
    }

    [Fact, Trait("Id", "SD-UT-813"), Trait("Rule", "SD-BR-813")]
    public void TheRowLimit_IsOfCustomers_ByName()
    {
        var rows = CustomerListReport.Rows([Gamma, Beta, Alpha], [], "USD", 2);

        rows.Select(r => r.Customer.CName).Should().Equal("ALPHA TRADING", "BETA STORES");
    }

    [Theory, Trait("Id", "SD-UT-813"), Trait("Rule", "SD-BR-813")]
    [InlineData(null, 200)]
    [InlineData(0, 200)]
    [InlineData(-5, 200)]
    [InlineData(1, 1)]
    [InlineData(500, 500)]
    public void RowsOf_Is200_WithoutAPositiveNumber(int? rows, int expected) =>
        CustomerListReport.RowsOf(rows).Should().Be(expected);

    private static CustomerListCustomer Customer(long id, string name, string? currency) =>
        new(id, name, currency, "LEE", "555-0100", null, null, "1 MAIN ST", null, "DALLAS", "TX", "75001", "KIM");
}
