using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Domain.Tests.Mm.Reports;

/// <summary>Vendor balance report rules (MM-BR-975, MM-BR-978, MM-BR-981). Base currency USD (2 decimals), KRW has 0.</summary>
public class VendorBalanceReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);

    [Fact, Trait("Id", "MM-UT-978"), Trait("Id", "MM-UC-016-T02")]
    public void Period_IsTheLast120Days_ByDefault()
    {
        var today = new DateOnly(2026, 12, 5);

        VendorBalanceReport.Period(null, null, today).Should().Be((new DateOnly(2026, 8, 7), today));
        VendorBalanceReport.Period(null, new(2026, 6, 30), today).Should().Be((new DateOnly(2026, 3, 2), new DateOnly(2026, 6, 30)));
        VendorBalanceReport.Period(new(2026, 1, 1), null, today).Should().Be((new DateOnly(2026, 1, 1), today));
    }

    [Fact, Trait("Id", "MM-UT-978"), Trait("Rule", "MM-BR-978")]
    public void Summarize_GivesEachVendorsBalance_ByName_LeavingOutVendorsWithOnlyPaidUpInvoices()
    {
        VendorBalanceDocument[] documents =
        [
            Invoice(1, 20, "ZETA", total: 100m, paid: 40m),
            Invoice(2, 10, "ACME", total: 300m, paid: 0m),
            Invoice(3, 10, "ACME", total: 50m, paid: 20m),
            Invoice(4, 30, "MID", total: 70m, paid: 70m),
        ];

        var result = VendorBalanceReport.Summarize(documents, "USD", Rounder);

        result.Rows.Select(r => (r.VendorName, r.BalAmt)).Should().Equal(("ACME", 330m), ("ZETA", 60m));
    }

    [Fact, Trait("Id", "MM-UT-978"), Trait("Id", "MM-UT-975"), Trait("Id", "MM-UC-023-T02")]
    public void TheSummaryAmount_IsTheDetailTotal_AndTheLastRunningBalanceOfEachVendor()
    {
        VendorBalanceDocument[] documents =
        [
            Invoice(1, 10, "ACME", total: 300m, paid: 100m, invoiceDt: new(2026, 11, 2)),
            Invoice(2, 10, "ACME", total: 50m, paid: 0m, invoiceDt: new(2026, 11, 1)),
            DebitMemo(3, 10, "ACME", total: -30m, invoiceDt: new(2026, 11, 3)),
            Invoice(4, 20, "BOLT", total: 90m, paid: 10m),
        ];

        var summary = VendorBalanceReport.Summarize(documents, "USD", Rounder);
        var detail = VendorBalanceReport.Detail(documents, "USD", Rounder);

        detail.Rows.Select(r => (r.DocumentId, r.RunAmt)).Should().Equal((2L, 50m), (1L, 250m), (3L, 220m), (4L, 80m));
        foreach (var vendor in summary.Rows)
        {
            detail.Rows.Where(r => r.VendorId == vendor.VendorId).Sum(r => r.Amounts.BalAmt).Should().Be(vendor.BalAmt);
            detail.Rows.Last(r => r.VendorId == vendor.VendorId).RunAmt.Should().Be(vendor.BalAmt);
        }
        summary.CurrencyTotals.Should().BeEquivalentTo(detail.CurrencyTotals);
        summary.BaseTotal.Should().Be(detail.BaseTotal);
    }

    [Fact, Trait("Id", "MM-UT-975"), Trait("Id", "MM-UC-023-T03"), Trait("Id", "MM-UC-023-T04"), Trait("Rule", "MM-BR-975")]
    public void Detail_LeavesOutZeroBalances_KeepsADebitMemoNegative_AndSortsByVendorThenInvoiceDate()
    {
        VendorBalanceDocument[] documents =
        [
            Invoice(1, 20, "BOLT", total: 90m, paid: 0m, invoiceDt: new(2026, 11, 1)),
            Invoice(2, 10, "ACME", total: 60m, paid: 60m, invoiceDt: new(2026, 11, 1)),
            DebitMemo(3, 10, "ACME", total: -25m, invoiceDt: new(2026, 11, 20)),
            Invoice(4, 10, "ACME", total: 100m, paid: 30m, invoiceDt: new(2026, 11, 5)),
        ];

        var result = VendorBalanceReport.Detail(documents, "USD", Rounder);

        result.Rows.Select(r => (r.DocumentId, r.Type, r.Amounts.TotAmt, r.Amounts.ClsAmt, r.Amounts.BalAmt, r.RunAmt)).Should().Equal(
            (4L, "INV", 100m, 30m, 70m, 70m),
            (3L, "DM", -25m, 0m, -25m, 45m),
            (1L, "INV", 90m, 0m, 90m, 90m));
        result.CurrencyTotals.Single().Amounts.Should().Be(new VendorBalanceAmounts(165m, 30m, 135m));
    }

    [Fact, Trait("Id", "MM-UT-981"), Trait("Rule", "MM-BR-981")]
    public void EachCurrency_IsGroupedAndTotalled_AndTheBaseTotalUsesTheShareOfTheBalance()
    {
        VendorBalanceDocument[] documents =
        [
            Invoice(1, 10, "ACME", total: 200m, paid: 50m),
            // KRW 1,000,000 = 740.00 USD; 300,000 left is 30 % of the base total: 222.00
            Invoice(2, 10, "ACME", total: 1_000_000m, paid: 700_000m, currency: "KRW", baseTotal: 740m),
            Invoice(3, 20, "BOLT", total: 10m, paid: 0m),
        ];

        var result = VendorBalanceReport.Summarize(documents, "USD", Rounder);

        result.Rows.Select(r => (r.CurrencyCode, r.VendorName, r.BalAmt)).Should().Equal(
            ("KRW", "ACME", 300_000m), ("USD", "ACME", 150m), ("USD", "BOLT", 10m));
        result.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.BalAmt)).Should().Equal(("KRW", 300_000m), ("USD", 160m));
        result.BaseTotal.Should().Be(new VendorBalanceAmounts(950m, 568m, 382m));
    }

    [Fact, Trait("Id", "MM-UT-975")]
    public void TheRunningBalance_StartsAgainForEachCurrencyOfAVendor()
    {
        VendorBalanceDocument[] documents =
        [
            Invoice(1, 10, "ACME", total: 100m, paid: 0m),
            Invoice(2, 10, "ACME", total: 5_000m, paid: 0m, currency: "KRW", baseTotal: 3.7m),
        ];

        var result = VendorBalanceReport.Detail(documents, "USD", Rounder);

        result.Rows.Select(r => (r.CurrencyCode, r.RunAmt)).Should().Equal(("KRW", 5_000m), ("USD", 100m));
    }

    private static VendorBalanceDocument Invoice(
        long id, long vendorId, string name, decimal total, decimal paid, DateOnly? invoiceDt = null, string currency = "USD",
        decimal? baseTotal = null)
    {
        var date = invoiceDt ?? new DateOnly(2026, 11, 1);
        return new(id, vendorId, name, "INV", $"VI{id:D10}", $"R{id}", date, date.AddDays(30), total, paid, total - paid,
            baseTotal ?? total, currency);
    }

    private static VendorBalanceDocument DebitMemo(long id, long vendorId, string name, decimal total, DateOnly invoiceDt) =>
        new(id, vendorId, name, VendorBalanceDocument.DebitMemoType, $"VI{id:D10}", $"R{id}", invoiceDt, invoiceDt, total, 0m, total, total, "USD");
}
