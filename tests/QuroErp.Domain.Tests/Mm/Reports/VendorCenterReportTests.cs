using FluentAssertions;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Domain.Tests.Mm.Reports;

/// <summary>Vendor center rules (MM-BR-977, MM-BR-971). Base currency USD.</summary>
public class VendorCenterReportTests
{
    private static readonly VendorCenterVendor Alpha = new(1, "ALPHA SUPPLY", null);
    private static readonly VendorCenterVendor Beta = new(2, "BETA PARTS", "KRW");
    private static readonly VendorCenterVendor Gamma = new(3, "GAMMA TOOLS", null);

    [Fact, Trait("Id", "MM-UT-977"), Trait("Id", "MM-UC-026-T01"), Trait("Rule", "MM-BR-977")]
    public void AmtDue_IsTheSumOfTheBalances_DebitMemosIncluded()
    {
        VendorCenterInvoice[] invoices =
        [
            new(1, "INV", "OP", "USD", 500m),
            new(1, "INV", "PA", "USD", 120.5m),
            new(1, "DM", "OP", "USD", -40m),
        ];

        var rows = VendorCenterReport.Rows([Alpha], invoices, "USD");

        rows.Should().Equal(new VendorCenterRow(1, "ALPHA SUPPLY", "USD", 580.5m));
    }

    [Fact, Trait("Id", "MM-UT-971"), Trait("Rule", "MM-BR-971")]
    public void AVoidInvoice_IsLeftOut()
    {
        VendorCenterInvoice[] invoices = [new(1, "INV", "OP", "USD", 100m), new(1, "INV", "VO", "USD", 900m)];

        VendorCenterReport.Rows([Alpha], invoices, "USD").Single().AmtDue.Should().Be(100m);
    }

    [Fact, Trait("Id", "MM-UT-977"), Trait("Rule", "MM-BR-977")]
    public void VendorsShowByName_AVendorWithNothingDue_ShowsWith0InItsOwnCurrency()
    {
        VendorCenterInvoice[] invoices = [new(3, "INV", "OP", "USD", 10m), new(1, "INV", "OP", "USD", 50m), new(1, "DM", "OP", "USD", -50m)];

        var rows = VendorCenterReport.Rows([Gamma, Beta, Alpha], invoices, "USD");

        rows.Select(r => (r.VName, r.CurrencyCode, r.AmtDue)).Should().Equal(
            ("ALPHA SUPPLY", "USD", 0m), ("BETA PARTS", "KRW", 0m), ("GAMMA TOOLS", "USD", 10m));
    }

    [Fact, Trait("Id", "MM-UT-977"), Trait("Rule", "MM-BR-981")]
    public void BalancesInTwoCurrencies_GiveARowEach_ByCurrency()
    {
        VendorCenterInvoice[] invoices = [new(1, "INV", "OP", "USD", 30m), new(1, "INV", "OP", "KRW", 10_000m), new(1, "INV", "OP", "EUR", 0m)];

        var rows = VendorCenterReport.Rows([Alpha], invoices, "USD");

        rows.Select(r => (r.CurrencyCode, r.AmtDue)).Should().Equal(("KRW", 10_000m), ("USD", 30m));
    }
}
