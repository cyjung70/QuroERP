using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>AR status report rules (SD-BR-801, SD-BR-802, SD-BR-804, SD-BR-821). Base currency USD (2 decimals), KRW has 0.</summary>
public class ArStatusReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);
    private static readonly DateOnly AsOf = new(2026, 12, 5);

    [Theory, Trait("Id", "SD-UT-802"), Trait("Id", "SD-UC-034-T01"), Trait("Rule", "SD-BR-802")]
    [InlineData(-3, 0), InlineData(0, 0), InlineData(1, 1), InlineData(30, 1), InlineData(31, 2), InlineData(60, 2), InlineData(61, 3),
     InlineData(90, 3), InlineData(91, 4)]
    public void TheDaysPastTheDueDate_GiveTheAgingAndTheBucket(int daysPastDue, int bucket)
    {
        var invoice = Invoice(1, 10, "ALPHA", total: 100m, dueDt: AsOf.AddDays(-daysPastDue));

        var line = ArStatusReport.Lines([invoice], [], AsOf, 30, "USD", Rounder).Rows.Single();

        line.Aging.Should().Be(daysPastDue);
        line.Bucket.Should().Be(bucket);
    }

    [Fact, Trait("Id", "SD-UT-802"), Trait("Rule", "SD-BR-802")]
    public void ACreditMemo_AgesFromItsDocumentDate_AndTheBucketDaysMoveTheBuckets()
    {
        var memo = CreditMemo(1, 10, "ALPHA", total: -40m, dnDt: new(2026, 11, 5));

        ArStatusReport.Lines([memo], [], AsOf, 30, "USD", Rounder).Rows.Single().Should().Match<ArStatusLine>(l => l.Aging == 30 && l.Bucket == 1);
        // 30 days with N = 10: over 20 and up to 30 is the third bucket
        ArStatusReport.Lines([memo], [], AsOf, 10, "USD", Rounder).Rows.Single().Bucket.Should().Be(3);
    }

    [Fact, Trait("Id", "SD-UT-801"), Trait("Rule", "SD-BR-801")]
    public void AClearingLineAfterTheAsOfDate_IsNotCounted()
    {
        var invoice = Invoice(1, 10, "ALPHA", total: 500m);
        var memo = CreditMemo(2, 10, "ALPHA", total: -100m);
        ArClearing[] clearings =
        [
            new(1, ArClearingKind.Receipt, new(2026, 11, 30), 150m),
            new(1, ArClearingKind.CreditApplied, AsOf, 60m),
            new(1, ArClearingKind.Receipt, new(2026, 12, 6), 200m),
            new(2, ArClearingKind.CreditUsed, AsOf, 60m),
            new(2, ArClearingKind.CreditUsed, new(2026, 12, 9), 40m),
        ];

        var rows = ArStatusReport.Lines([invoice, memo], clearings, AsOf, 30, "USD", Rounder).Rows;

        rows.Select(r => (r.DocumentId, r.TotAmt, r.BalAmt)).Should().BeEquivalentTo(new[] { (1L, 500m, 290m), (2L, -100m, -40m) });
    }

    // SD-UC-034-T03: an as-of date after every clearing line gives each document its current balance: the total less every receipt
    // and applied credit, the Credit Memo's applied amounts added back
    [Fact, Trait("Id", "SD-UC-034-T03"), Trait("Id", "SD-UT-801"), Trait("Rule", "SD-BR-801")]
    public void AnAsOfDateAfterToday_GivesTheCurrentBalances()
    {
        ArAgingDocument[] documents =
        [
            Invoice(1, 10, "ALPHA", total: 500m),
            Invoice(2, 20, "BETA", total: 80m),
            CreditMemo(3, 10, "ALPHA", total: -100m),
        ];
        ArClearing[] clearings =
        [
            new(1, ArClearingKind.Receipt, new(2026, 11, 30), 150m),
            new(1, ArClearingKind.CreditApplied, AsOf, 60m),
            new(3, ArClearingKind.CreditUsed, AsOf, 60m),
            new(2, ArClearingKind.Receipt, AsOf, 80m),
        ];
        // bal_amt as the documents keep it after these lines
        var current = new Dictionary<long, decimal> { [1] = 290m, [2] = 0m, [3] = -40m };

        var rows = ArStatusReport.Lines(documents, clearings, AsOf.AddYears(1), 30, "USD", Rounder).Rows;

        rows.Select(r => (r.DocumentId, r.BalAmt)).Should()
            .BeEquivalentTo(current.Where(c => c.Value != 0).Select(c => (c.Key, c.Value)));
    }

    [Fact, Trait("Id", "SD-UT-804"), Trait("Id", "SD-UT-821"), Trait("Id", "SD-UC-034-T01"), Trait("Rule", "SD-BR-804"), Trait("Rule", "SD-BR-821")]
    public void Lines_ByCurrencyBucketAgeAndCustomer_LeaveOutZeroBalancesAndLaterDocuments_AndTotalEachCurrencyAndTheBase()
    {
        ArAgingDocument[] documents =
        [
            Invoice(1, 20, "BETA", total: 100m, dueDt: new(2026, 12, 20)),
            Invoice(2, 20, "BETA", total: 50m, dueDt: new(2026, 11, 20)),
            Invoice(3, 10, "ALPHA", total: 80m, dueDt: new(2026, 10, 1)),
            // received in full on the as-of date
            Invoice(4, 10, "ALPHA", total: 40m),
            // a Credit Memo is a negative line in the bucket of its document date
            CreditMemo(5, 10, "ALPHA", total: -30m, dnDt: new(2026, 11, 20)),
            // 1,350,000 KRW stored as 999.00 USD; half is received, so half the base amount counts
            Invoice(6, 10, "ALPHA", total: 1_350_000m, dueDt: new(2026, 8, 1), currency: "KRW", baseTotal: 999m),
            // dated after the as-of date
            Invoice(7, 10, "ALPHA", total: 70m, dnDt: new(2026, 12, 6)),
        ];
        ArClearing[] clearings = [new(4, ArClearingKind.Receipt, AsOf, 40m), new(6, ArClearingKind.Receipt, AsOf, 675_000m)];

        var result = ArStatusReport.Lines(documents, clearings, AsOf, 30, "USD", Rounder);

        // USD: BETA Current (−15 days), then 15 days ALPHA before BETA, then ALPHA 65 days
        result.Rows.Select(r => (r.CurrencyCode, r.Bucket, r.Aging, r.CustomerName, r.DocumentId, r.BalAmt)).Should().Equal(
            ("KRW", 4, 126, "ALPHA", 6L, 675_000m),
            ("USD", 0, -15, "BETA", 1L, 100m),
            ("USD", 1, 15, "ALPHA", 5L, -30m),
            ("USD", 1, 15, "BETA", 2L, 50m),
            ("USD", 3, 65, "ALPHA", 3L, 80m));
        result.CurrencyTotals.Should().Equal(new ArStatusTotal("KRW", 1_350_000m, 675_000m), new ArStatusTotal("USD", 200m, 200m));
        // 200.00 USD + 999.00 × 675,000 / 1,350,000 = 499.50
        result.BaseTotal.Should().Be(new ArStatusTotal("USD", 1199m, 699.5m));
    }

    [Fact, Trait("Id", "SD-UT-804")]
    public void Lines_OfTheSameAgeAndCustomer_GoByDocumentDateThenNumber()
    {
        ArAgingDocument[] documents =
        [
            Invoice(1, 10, "ALPHA", dnDt: new(2026, 11, 3), dueDt: AsOf) with { DnNo = "B" },
            Invoice(2, 10, "ALPHA", dnDt: new(2026, 11, 3), dueDt: AsOf) with { DnNo = "A" },
            Invoice(3, 10, "ALPHA", dnDt: new(2026, 11, 1), dueDt: AsOf) with { DnNo = "C" },
        ];

        ArStatusReport.Lines(documents, [], AsOf, 30, "USD", Rounder).Rows.Select(r => r.DnNo).Should().Equal("C", "A", "B");
    }

    // SD-UC-034-T02: the totals are those of the AR aging report of the same documents and conditions, and each bucket's balance in
    // the aging report is the status lines of that bucket
    [Fact, Trait("Id", "SD-UC-034-T02"), Trait("Id", "SD-UT-804"), Trait("Rule", "SD-BR-804")]
    public void TheTotals_AreThoseOfTheAgingAnalysis()
    {
        ArAgingDocument[] documents =
        [
            Invoice(1, 20, "BETA", total: 100m, dueDt: new(2026, 12, 20)),
            Invoice(2, 20, "BETA", total: 50m, dueDt: new(2026, 11, 20)),
            Invoice(3, 10, "ALPHA", total: 80m, dueDt: new(2026, 10, 1)),
            Invoice(4, 10, "ALPHA", total: 40m),
            Invoice(5, 10, "ALPHA", total: 90m, dueDt: new(2026, 5, 1)),
            CreditMemo(8, 10, "ALPHA", total: -25m, dnDt: new(2026, 9, 1)),
            Invoice(6, 10, "ALPHA", total: 1_350_000m, dueDt: new(2026, 8, 1), currency: "KRW", baseTotal: 999m),
            Invoice(7, 30, "GAMMA", total: 333.33m, dueDt: new(2026, 9, 30), currency: "KRW", baseTotal: 0.25m),
        ];
        ArClearing[] clearings =
        [
            new(4, ArClearingKind.Receipt, AsOf, 40m), new(6, ArClearingKind.Receipt, AsOf, 675_000m),
            new(5, ArClearingKind.Receipt, new(2026, 6, 1), 10m), new(3, ArClearingKind.Receipt, AsOf.AddDays(1), 80m),
            new(5, ArClearingKind.CreditApplied, new(2026, 9, 2), 5m), new(8, ArClearingKind.CreditUsed, new(2026, 9, 2), 5m),
        ];

        var status = ArStatusReport.Lines(documents, clearings, AsOf, 30, "USD", Rounder);
        var aging = ArAgingReport.Summarize(documents, clearings, AsOf, 30, "USD", Rounder);

        status.CurrencyTotals.Select(t => (t.CurrencyCode, t.TotAmt, t.BalAmt)).Should()
            .Equal(aging.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.ArAmt, t.Amounts.BalAmt)));
        (status.BaseTotal.TotAmt, status.BaseTotal.BalAmt).Should().Be((aging.BaseTotal.ArAmt, aging.BaseTotal.BalAmt));
        foreach (var currency in aging.CurrencyTotals)
        {
            var a = currency.Amounts;
            var byBucket = new[] { a.CurAmt, a.OneAmt, a.TwoAmt, a.ThreeAmt, a.FourAmt };
            for (var bucket = 0; bucket < 5; bucket++)
            {
                status.Rows.Where(r => r.CurrencyCode == currency.CurrencyCode && r.Bucket == bucket).Sum(r => r.BalAmt)
                    .Should().Be(byBucket[bucket], $"{currency.CurrencyCode} bucket {bucket}");
            }
        }
    }

    [Fact, Trait("Id", "SD-UT-804")]
    public void Lines_OfNoOpenDocument_AreEmpty_WithZeroTotals()
    {
        var result = ArStatusReport.Lines(
            [Invoice(1, 10, "ALPHA", total: 20m)], [new(1, ArClearingKind.Receipt, AsOf, 20m)], AsOf, 30, "USD", Rounder);

        result.Rows.Should().BeEmpty();
        result.CurrencyTotals.Should().BeEmpty();
        result.BaseTotal.Should().Be(new ArStatusTotal("USD", 0m, 0m));
    }

    private static ArAgingDocument Invoice(
        long id, long customerId, string name, decimal total = 100m, DateOnly? dnDt = null, DateOnly? dueDt = null, string currency = "USD",
        decimal? baseTotal = null) =>
        new(id, customerId, name, "IV", "DN" + id, dnDt ?? new(2026, 11, 1), dueDt ?? dnDt ?? new(2026, 12, 1), total, baseTotal ?? total,
            currency);

    private static ArAgingDocument CreditMemo(long id, long customerId, string name, decimal total = -100m, DateOnly? dnDt = null) =>
        new(id, customerId, name, ArAgingDocument.CreditMemoType, "DN" + id, dnDt ?? new(2026, 11, 1), null, total, total, "USD");
}
