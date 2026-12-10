using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>AR aging report rules (SD-BR-801, SD-BR-802, SD-BR-803, SD-BR-821). Base currency USD (2 decimals), KRW has 0.</summary>
public class ArAgingReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);
    private static readonly DateOnly AsOf = new(2026, 12, 5);

    [Theory, Trait("Id", "SD-UT-802"), Trait("Id", "SD-UC-032-T01")]
    [InlineData(-3, 0), InlineData(0, 0), InlineData(1, 1), InlineData(30, 1), InlineData(31, 2), InlineData(60, 2), InlineData(61, 3),
     InlineData(90, 3), InlineData(91, 4)]
    public void BucketOf_With30Days_PutsTheBoundaryAgesInTheirBuckets(int age, int bucket) =>
        ArAgingReport.BucketOf(age, 30).Should().Be(bucket);

    [Theory, Trait("Id", "SD-UT-802")]
    [InlineData(45, 1), InlineData(46, 2), InlineData(90, 2), InlineData(91, 3), InlineData(135, 3), InlineData(136, 4)]
    public void BucketOf_With45Days_MovesTheBoundaries(int age, int bucket) => ArAgingReport.BucketOf(age, 45).Should().Be(bucket);

    [Theory, Trait("Id", "SD-UT-802")]
    [InlineData(null, 30), InlineData(1, 1), InlineData(365, 365), InlineData(0, null), InlineData(366, null), InlineData(-5, null)]
    public void DaysOf_Is30ByDefault_AndOnly1To365(int? days, int? expected) => ArAgingReport.DaysOf(days).Should().Be(expected);

    [Fact, Trait("Id", "SD-UT-802"), Trait("Id", "SD-UC-032-T02")]
    public void AgeOf_AnInvoiceCountsFromItsDueDate_ACreditMemoFromItsDate()
    {
        ArAgingReport.AgeOf(Invoice(1, 10, "A", dnDt: new(2026, 10, 1), dueDt: new(2026, 11, 5)), AsOf).Should().Be(30);
        ArAgingReport.AgeOf(CreditMemo(2, 10, "A", dnDt: new(2026, 10, 1), dueDt: new(2026, 11, 5)), AsOf).Should().Be(65);
    }

    [Fact, Trait("Id", "SD-UT-801"), Trait("Id", "SD-UC-032-T03")]
    public void BalanceOf_CountsOnlyTheClearingDatedOnOrBeforeTheAsOfDate()
    {
        var invoice = Invoice(1, 10, "A", total: 500m);
        var memo = CreditMemo(2, 10, "A", total: -100m);
        ArClearing[] clearings =
        [
            new(1, ArClearingKind.Receipt, new(2026, 11, 30), 150m),
            new(1, ArClearingKind.Receipt, new(2026, 12, 6), 200m),
            new(1, ArClearingKind.CreditApplied, AsOf, 60m),
            new(2, ArClearingKind.CreditUsed, AsOf, 60m),
            new(2, ArClearingKind.CreditUsed, new(2026, 12, 9), 40m),
        ];

        ArAgingReport.BalanceOf(invoice, clearings, AsOf).Should().Be(290m);
        ArAgingReport.BalanceOf(memo, clearings, AsOf).Should().Be(-40m);
        // SD-UC-032-T04: after every line, the current balance
        ArAgingReport.BalanceOf(invoice, clearings, new(2026, 12, 31)).Should().Be(90m);
        ArAgingReport.BalanceOf(memo, clearings, new(2026, 12, 31)).Should().Be(0m);
    }

    [Fact, Trait("Id", "SD-UT-803"), Trait("Id", "SD-UT-821")]
    public void Summarize_GroupsByCurrencyAndCustomer_LeavesOutZeroBalances_AndTotalsEachCurrencyAndTheBase()
    {
        ArAgingDocument[] documents =
        [
            Invoice(1, 20, "BETA", total: 100m, dueDt: new(2026, 12, 20)),
            Invoice(2, 20, "BETA", total: 50m, dueDt: new(2026, 11, 20)),
            Invoice(3, 10, "ALPHA", total: 80m, dueDt: new(2026, 10, 1)),
            Invoice(4, 10, "ALPHA", total: 40m),
            // 1,350,000 KRW stored as 999.00 USD; half is paid, so half the base amount counts
            Invoice(5, 10, "ALPHA", total: 1_350_000m, dueDt: new(2026, 8, 1), currency: "KRW", baseTotal: 999m),
            // dated after the as-of date
            Invoice(6, 10, "ALPHA", total: 70m, dnDt: new(2026, 12, 6)),
        ];
        ArClearing[] clearings =
        [
            new(4, ArClearingKind.Receipt, AsOf, 40m),
            new(5, ArClearingKind.Receipt, AsOf, 675_000m),
        ];

        var result = ArAgingReport.Summarize(documents, clearings, AsOf, 30, "USD", Rounder);

        result.Rows.Select(r => (r.CurrencyCode, r.CustomerName, r.Amounts)).Should().Equal(
            ("KRW", "ALPHA", new ArAgingAmounts(1_350_000m, 675_000m, 675_000m, 0, 0, 0, 0, 675_000m)),
            ("USD", "ALPHA", new ArAgingAmounts(80m, 0, 80m, 0, 0, 0, 80m, 0)),
            ("USD", "BETA", new ArAgingAmounts(150m, 0, 150m, 100m, 50m, 0, 0, 0)));
        result.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.BalAmt)).Should().Equal(("KRW", 675_000m), ("USD", 230m));
        // 230.00 USD + 999.00 × 675,000 / 1,350,000 = 499.50
        result.BaseTotal.Should().Be(new ArAgingAmounts(1229m, 499.5m, 729.5m, 100m, 50m, 0, 80m, 499.5m));
    }

    [Fact, Trait("Id", "SD-UT-803"), Trait("Id", "SD-UC-033-T01"), Trait("Id", "SD-UC-033-T02")]
    public void Detail_ListsTheOpenDocuments_ACreditMemoNegative_AndTotalsLikeTheSummary()
    {
        ArAgingDocument[] documents =
        [
            Invoice(1, 10, "ALPHA", total: 300m, dnDt: new(2026, 11, 2), dueDt: new(2026, 11, 20)),
            CreditMemo(2, 10, "ALPHA", total: -50m, dnDt: new(2026, 11, 1)),
            Invoice(3, 10, "ALPHA", total: 20m),
        ];
        ArClearing[] clearings = [new(3, ArClearingKind.Receipt, AsOf, 20m)];

        var detail = ArAgingReport.Detail(documents, clearings, AsOf, 30, "USD", Rounder);
        var summary = ArAgingReport.Summarize(documents, clearings, AsOf, 30, "USD", Rounder);

        detail.Rows.Select(r => (r.DnNo, r.Type, r.Days, r.Amounts.BalAmt)).Should().Equal(("D2", "CM", 34, -50m), ("D1", "IV", 15, 300m));
        detail.CurrencyTotals.Single().Amounts.BalAmt.Should().Be(summary.Rows.Single().Amounts.BalAmt).And.Be(250m);
        detail.BaseTotal.Should().Be(summary.BaseTotal);
    }

    private static ArAgingDocument Invoice(
        long id, long customerId, string name, decimal total = 100m, DateOnly? dnDt = null, DateOnly? dueDt = null, string currency = "USD",
        decimal? baseTotal = null) =>
        new(id, customerId, name, "IV", "D" + id, dnDt ?? new(2026, 11, 1), dueDt ?? dnDt ?? new(2026, 12, 1), total, baseTotal ?? total, currency);

    private static ArAgingDocument CreditMemo(long id, long customerId, string name, decimal total = -100m, DateOnly? dnDt = null, DateOnly? dueDt = null) =>
        new(id, customerId, name, ArAgingDocument.CreditMemoType, "D" + id, dnDt ?? new(2026, 11, 1), dueDt ?? dnDt ?? new(2026, 11, 1), total, total, "USD");
}
