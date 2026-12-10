using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Customer balance report rules (SD-BR-801, SD-BR-805, SD-BR-821). Base currency USD (2 decimals), KRW has 0.</summary>
public class CustomerBalanceReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);
    private static readonly DateOnly AsOf = new(2026, 12, 5);

    // ALPHA (10): invoice 1 of 500 paid 150 + 10 discount on the as-of date and 100 the day after; invoice 2 of 200 with 60 of the
    // Credit Memo 3 (−100) applied on the as-of date; a KRW invoice of 10,000 (7.40 USD). BETA (20): an invoice of 30 and a Credit
    // Memo of −30, a 0 balance. GAMMA (30): an invoice of 40 dated after the as-of date.
    private static readonly ArAgingDocument[] Documents =
    [
        Doc(1, 10, "ALPHA", "IV", "DN0000001", new(2026, 11, 1), 500m),
        Doc(2, 10, "ALPHA", "IV", "DN0000002", new(2026, 11, 20), 200m),
        Doc(3, 10, "ALPHA", "CM", "CM0000001", new(2026, 11, 25), -100m),
        Doc(4, 10, "ALPHA", "IV", "DN0000004", new(2026, 12, 1), 10_000m, 7.4m, "KRW"),
        Doc(5, 20, "BETA", "IV", "DN0000005", new(2026, 11, 2), 30m),
        Doc(6, 20, "BETA", "CM", "CM0000002", new(2026, 11, 3), -30m),
        Doc(7, 30, "GAMMA", "IV", "DN0000007", new(2026, 12, 6), 40m),
    ];

    private static readonly CustomerBalanceClearing[] Clearings =
    [
        new(1, ArClearingKind.Receipt, AsOf, 150m, 10m),
        new(1, ArClearingKind.Receipt, AsOf.AddDays(1), 100m, 0m),
        new(2, ArClearingKind.CreditApplied, AsOf, 60m, 0m),
        new(3, ArClearingKind.CreditUsed, AsOf, 60m, 0m),
    ];

    [Fact, Trait("Id", "SD-UT-801"), Trait("Rule", "SD-BR-801")]
    public void AmountsOf_SplitsReceiptDiscountAndCredit_CountingOnlyLinesOnOrBeforeTheAsOfDate()
    {
        CustomerBalanceReport.AmountsOf(Documents[0], Clearings, AsOf).Should().Be(new CustomerBalanceAmounts(500m, 150m, 10m, 0m, 340m));
        CustomerBalanceReport.AmountsOf(Documents[1], Clearings, AsOf).Should().Be(new CustomerBalanceAmounts(200m, 0m, 0m, 60m, 140m));
        // The Credit Memo's own applied amount raises its negative balance, so its credit counts negative
        CustomerBalanceReport.AmountsOf(Documents[2], Clearings, AsOf).Should().Be(new CustomerBalanceAmounts(-100m, 0m, 0m, -60m, -40m));
        // A day later the later receipt counts too, the same balance ArAgingReport.BalanceOf gives
        CustomerBalanceReport.AmountsOf(Documents[0], Clearings, AsOf.AddDays(1)).BalAmt.Should()
            .Be(ArAgingReport.BalanceOf(Documents[0], Clearings.Select(c => c.ToArClearing()), AsOf.AddDays(1))).And.Be(240m);
    }

    [Fact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UC-035-T01"), Trait("Rule", "SD-BR-805")]
    public void Summarize_LeavesOutCustomersWithA0Balance_AndLaterDocuments_ByCurrencyThenName()
    {
        var result = CustomerBalanceReport.Summarize(Documents, Clearings, AsOf, 200, "USD", Rounder);

        result.Rows.Select(r => (r.CurrencyCode, r.CustomerName, r.Amounts.BalAmt)).Should().Equal(
            ("KRW", "ALPHA", 10_000m), ("USD", "ALPHA", 440m));
        result.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.BalAmt)).Should().Equal(("KRW", 10_000m), ("USD", 440m));
        result.BaseTotal.BalAmt.Should().Be(447.4m);
    }

    [Fact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UC-035-T02"), Trait("Rule", "SD-BR-805")]
    public void Summarize_TakesAtMostTheMaxRows_AndTotalsOnlyThoseRows()
    {
        ArAgingDocument[] documents =
        [
            Doc(1, 10, "ALPHA", "IV", "DN1", new(2026, 11, 1), 10m),
            Doc(2, 20, "BETA", "IV", "DN2", new(2026, 11, 1), 20m),
            Doc(3, 30, "CAPPA", "IV", "DN3", new(2026, 11, 1), 30m),
        ];

        var result = CustomerBalanceReport.Summarize(documents, [], AsOf, 2, "USD", Rounder);

        result.Rows.Select(r => r.CustomerName).Should().Equal("ALPHA", "BETA");
        result.CurrencyTotals.Single().Amounts.BalAmt.Should().Be(30m);
        result.BaseTotal.BalAmt.Should().Be(30m);
    }

    [Theory, Trait("Id", "SD-UT-805")]
    [InlineData(null, 200), InlineData(0, 200), InlineData(-1, 200), InlineData(1, 1), InlineData(500, 500)]
    public void RowsOf_Is200WithoutAPositiveNumber(int? rows, int expected) => CustomerBalanceReport.RowsOf(rows).Should().Be(expected);

    [Fact, Trait("Id", "SD-UT-805"), Trait("Id", "SD-UC-036-T01"), Trait("Id", "SD-UC-036-T02"), Trait("Rule", "SD-BR-805")]
    public void Detail_ShowsEachDocumentWithTheRunningBalance_ItsLastValueTheSummaryRow()
    {
        var detail = CustomerBalanceReport.Detail(Documents, Clearings, AsOf, "USD", Rounder);
        var summary = CustomerBalanceReport.Summarize(Documents, Clearings, AsOf, 200, "USD", Rounder);

        // Invoice 1 is paid further only after the as-of date, so it shows with its as-of balance; the running balance starts again
        // for each customer and currency
        detail.Rows.Select(r => (r.CurrencyCode, r.DnNo, r.Amounts.BalAmt, r.CumAmt)).Should().Equal(
            ("KRW", "DN0000004", 10_000m, 10_000m),
            ("USD", "DN0000001", 340m, 340m),
            ("USD", "DN0000002", 140m, 480m),
            ("USD", "CM0000001", -40m, 440m),
            ("USD", "DN0000005", 30m, 30m),
            ("USD", "CM0000002", -30m, 0m));
        foreach (var row in summary.Rows)
        {
            detail.Rows.Last(r => r.CustomerId == row.CustomerId && r.CurrencyCode == row.CurrencyCode).CumAmt.Should().Be(row.Amounts.BalAmt);
        }
        detail.CurrencyTotals.Single(t => t.CurrencyCode == "USD").Amounts.Should().Be(new CustomerBalanceAmounts(600m, 150m, 10m, 0m, 440m));
    }

    [Fact, Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public void Detail_BaseTotal_TakesEachDocumentsBaseShare()
    {
        var detail = CustomerBalanceReport.Detail(
            [Doc(1, 10, "ALPHA", "IV", "DN1", new(2026, 11, 1), 10_000m, 7.4m, "KRW")],
            [new(1, ArClearingKind.Receipt, AsOf, 5_000m, 0m)], AsOf, "USD", Rounder);

        detail.BaseTotal.Should().Be(new CustomerBalanceAmounts(7.4m, 3.7m, 0m, 0m, 3.7m));
        detail.Rows.Single().CumAmt.Should().Be(5_000m);
    }

    private static ArAgingDocument Doc(
        long id, long customerId, string name, string type, string dnNo, DateOnly dnDt, decimal total, decimal? baseTotal = null,
        string currency = "USD") =>
        new(id, customerId, name, type, dnNo, dnDt, dnDt.AddDays(30), total, baseTotal ?? total, currency);
}
