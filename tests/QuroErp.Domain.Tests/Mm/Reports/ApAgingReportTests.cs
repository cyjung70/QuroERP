using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Mm.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Mm.Reports;

/// <summary>AP aging report rules (MM-BR-971, MM-BR-972, MM-BR-973, MM-BR-981). Base currency USD (2 decimals), KRW has 0.</summary>
public class ApAgingReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);
    private static readonly DateOnly AsOf = new(2026, 12, 5);

    [Theory, Trait("Id", "MM-UT-972"), Trait("Id", "MM-UC-021-T01")]
    [InlineData(0, 0), InlineData(1, 1), InlineData(30, 1), InlineData(31, 2), InlineData(60, 2), InlineData(61, 3), InlineData(90, 3),
     InlineData(91, 4)]
    public void TheDaysPastTheDueDate_PutTheBalanceInItsBucket(int daysPastDue, int bucket)
    {
        var invoice = Invoice(1, 10, "MAPLE", total: 100m, dueDt: AsOf.AddDays(-daysPastDue));

        var row = ApAgingReport.Summarize([invoice], [], AsOf, 30, "USD", Rounder).Rows.Single();

        ApAgingReport.AgeOf(invoice, AsOf).Should().Be(daysPastDue);
        new[] { row.Amounts.CurAmt, row.Amounts.OneAmt, row.Amounts.TwoAmt, row.Amounts.ThreeAmt, row.Amounts.FourAmt }
            .Select((amount, i) => (amount, i)).Where(x => x.amount != 0).Select(x => x.i).Should().Equal(bucket);
    }

    [Fact, Trait("Id", "MM-UT-972"), Trait("Rule", "MM-BR-972")]
    public void TheBucketsAndTheBucketDays_AreThoseOfTheArAgingReport()
    {
        foreach (var days in new[] { 1, 7, 30, 45, 365 })
        {
            for (var age = -5; age <= 3 * days + 5; age++)
            {
                ApAgingReport.BucketOf(age, days).Should().Be(ArAgingReport.BucketOf(age, days), $"age {age}, N {days}");
            }
        }
        foreach (var days in new int?[] { null, 0, 1, 30, 365, 366, -1 })
        {
            ApAgingReport.DaysOf(days).Should().Be(ArAgingReport.DaysOf(days));
        }
    }

    [Fact, Trait("Id", "MM-UT-972")]
    public void ADebitMemo_AgesFromItsDueDate_Too()
    {
        var memo = DebitMemo(1, 10, "MAPLE", total: -40m, invoiceDt: new(2026, 10, 1), dueDt: new(2026, 11, 5));

        ApAgingReport.AgeOf(memo, AsOf).Should().Be(30);
    }

    [Fact, Trait("Id", "MM-UT-971"), Trait("Id", "MM-UC-021-T03")]
    public void BalanceOf_CountsOnlyThePaymentLinesDatedOnOrBeforeTheAsOfDate()
    {
        var invoice = Invoice(1, 10, "MAPLE", total: 500m);
        var memo = DebitMemo(2, 10, "MAPLE", total: -100m);
        ApClearing[] clearings =
        [
            new(1, new(2026, 11, 30), 150m),
            new(1, AsOf, 60m),
            new(1, new(2026, 12, 6), 200m),
            new(2, AsOf, -60m),
            new(2, new(2026, 12, 9), -40m),
        ];

        Balance(invoice, clearings, AsOf).Should().Be(290m);
        Balance(memo, clearings, AsOf).Should().Be(-40m);
        // After every line: the current balance (total − every payment)
        Balance(invoice, clearings, new(2026, 12, 31)).Should().Be(90m);
        Balance(memo, clearings, new(2026, 12, 31)).Should().Be(0m);
    }

    [Fact, Trait("Id", "MM-UT-973"), Trait("Id", "MM-UT-981"), Trait("Id", "MM-UC-021-T02")]
    public void Summarize_GroupsByCurrencyAndVendor_LeavesOutZeroBalances_AndTotalsEachCurrencyAndTheBase()
    {
        ApAgingDocument[] documents =
        [
            Invoice(1, 20, "OAK", total: 100m, dueDt: new(2026, 12, 20)),
            Invoice(2, 20, "OAK", total: 50m, dueDt: new(2026, 11, 20)),
            Invoice(3, 10, "MAPLE", total: 80m, dueDt: new(2026, 10, 1)),
            Invoice(4, 10, "MAPLE", total: 40m),
            // a Debit Memo lowers the vendor's balance in the bucket of its due date
            DebitMemo(5, 10, "MAPLE", total: -30m, dueDt: new(2026, 10, 1)),
            // 1,350,000 KRW stored as 999.00 USD; half is paid, so half the base amount counts
            Invoice(6, 10, "MAPLE", total: 1_350_000m, dueDt: new(2026, 8, 1), currency: "KRW", baseTotal: 999m),
            // dated after the as-of date
            Invoice(7, 10, "MAPLE", total: 70m, invoiceDt: new(2026, 12, 6)),
        ];
        ApClearing[] clearings = [new(4, AsOf, 40m), new(6, AsOf, 675_000m)];

        var result = ApAgingReport.Summarize(documents, clearings, AsOf, 30, "USD", Rounder);

        result.Rows.Select(r => (r.CurrencyCode, r.VendorName, r.Amounts)).Should().Equal(
            ("KRW", "MAPLE", new ApAgingAmounts(1_350_000m, 675_000m, 675_000m, 0, 0, 0, 0, 675_000m)),
            ("USD", "MAPLE", new ApAgingAmounts(50m, 0, 50m, 0, 0, 0, 50m, 0)),
            ("USD", "OAK", new ApAgingAmounts(150m, 0, 150m, 100m, 50m, 0, 0, 0)));
        result.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.BalAmt)).Should().Equal(("KRW", 675_000m), ("USD", 200m));
        // 200.00 USD + 999.00 × 675,000 / 1,350,000 = 499.50
        result.BaseTotal.Should().Be(new ApAgingAmounts(1199m, 499.5m, 699.5m, 100m, 50m, 0, 50m, 499.5m));
    }

    [Fact, Trait("Id", "MM-UT-973")]
    public void Summarize_OfNoOpenDocument_IsEmpty_WithZeroTotals()
    {
        var result = ApAgingReport.Summarize([Invoice(1, 10, "MAPLE", total: 20m)], [new(1, AsOf, 20m)], AsOf, 30, "USD", Rounder);

        result.Rows.Should().BeEmpty();
        result.CurrencyTotals.Should().BeEmpty();
        result.BaseTotal.Should().Be(ApAgingAmounts.Zero);
    }

    private static decimal Balance(ApAgingDocument document, IEnumerable<ApClearing> clearings, DateOnly asOf) =>
        ApAgingReport.BalanceOf(document, clearings, asOf);

    private static ApAgingDocument Invoice(
        long id, long vendorId, string name, decimal total = 100m, DateOnly? invoiceDt = null, DateOnly? dueDt = null, string currency = "USD",
        decimal? baseTotal = null) =>
        new(id, vendorId, name, "INV", "VI" + id, invoiceDt ?? new(2026, 11, 1), dueDt ?? invoiceDt ?? new(2026, 12, 1), total,
            baseTotal ?? total, currency);

    private static ApAgingDocument DebitMemo(
        long id, long vendorId, string name, decimal total = -100m, DateOnly? invoiceDt = null, DateOnly? dueDt = null) =>
        new(id, vendorId, name, ApAgingDocument.DebitMemoType, "VI" + id, invoiceDt ?? new(2026, 11, 1), dueDt ?? invoiceDt ?? new(2026, 11, 1),
            total, total, "USD");
}
