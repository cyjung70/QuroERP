using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Mm.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Mm.Reports;

/// <summary>AP status report rules (MM-BR-971, MM-BR-972, MM-BR-974, MM-BR-981). Base currency USD (2 decimals), KRW has 0.</summary>
public class ApStatusReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);
    private static readonly DateOnly AsOf = new(2026, 12, 5);

    [Theory, Trait("Id", "MM-UT-972"), Trait("Id", "MM-UC-022-T01")]
    [InlineData(-3, 0), InlineData(0, 0), InlineData(1, 1), InlineData(30, 1), InlineData(31, 2), InlineData(60, 2), InlineData(61, 3),
     InlineData(90, 3), InlineData(91, 4)]
    public void TheDaysPastTheDueDate_GiveTheAgingAndTheBucket(int daysPastDue, int bucket)
    {
        var invoice = Invoice(1, 10, "MAPLE", total: 100m, dueDt: AsOf.AddDays(-daysPastDue));

        var line = ApStatusReport.Lines([invoice], [], AsOf, 30, "USD", Rounder).Rows.Single();

        line.Aging.Should().Be(daysPastDue);
        line.Bucket.Should().Be(bucket);
    }

    [Fact, Trait("Id", "MM-UT-972"), Trait("Rule", "MM-BR-972")]
    public void TheBucketsAndTheBucketDays_AreThoseOfTheArAgingReport()
    {
        foreach (var days in new[] { 1, 7, 30, 45, 365 })
        {
            for (var age = -5; age <= 3 * days + 5; age++)
            {
                ApStatusReport.BucketOf(age, days).Should().Be(ArAgingReport.BucketOf(age, days), $"age {age}, N {days}");
            }
        }
        foreach (var days in new int?[] { null, 0, 1, 30, 365, 366, -1 })
        {
            ApStatusReport.DaysOf(days).Should().Be(ArAgingReport.DaysOf(days));
        }
        ApStatusReport.DaysOutOfRangeCode.Should().Be(ArAgingReport.DaysOutOfRangeCode);
    }

    [Fact, Trait("Id", "MM-UT-972")]
    public void ADebitMemo_AgesFromItsDueDate_Too()
    {
        var memo = DebitMemo(1, 10, "MAPLE", total: -40m, invoiceDt: new(2026, 10, 1), dueDt: new(2026, 11, 5));

        ApStatusReport.AgeOf(memo, AsOf).Should().Be(30);
    }

    [Fact, Trait("Id", "MM-UT-971"), Trait("Id", "MM-UC-022-T03"), Trait("Rule", "MM-BR-971")]
    public void APaymentLineAfterTheAsOfDate_IsNotCounted()
    {
        var invoice = Invoice(1, 10, "MAPLE", total: 500m);
        var memo = DebitMemo(2, 10, "MAPLE", total: -100m);
        ApStatusClearing[] clearings =
        [
            new(1, new(2026, 11, 30), 150m),
            new(1, AsOf, 60m),
            new(1, new(2026, 12, 6), 200m),
            new(2, AsOf, -60m),
            new(2, new(2026, 12, 9), -40m),
        ];

        var rows = ApStatusReport.Lines([invoice, memo], clearings, AsOf, 30, "USD", Rounder).Rows;

        rows.Select(r => (r.DocumentId, r.TotAmt, r.BalAmt)).Should().BeEquivalentTo(new[] { (1L, 500m, 290m), (2L, -100m, -40m) });
        // After every line: the current balance (total − every payment); the paid Debit Memo is left out
        ApStatusReport.Lines([invoice, memo], clearings, new(2026, 12, 31), 30, "USD", Rounder).Rows
            .Select(r => (r.DocumentId, r.BalAmt)).Should().Equal((1L, 90m));
    }

    [Fact, Trait("Id", "MM-UT-974"), Trait("Id", "MM-UT-981"), Trait("Id", "MM-UC-022-T01"), Trait("Rule", "MM-BR-974")]
    public void Lines_ByCurrencyAgeAndVendor_LeaveOutZeroBalancesAndLaterInvoices_AndTotalEachCurrencyAndTheBase()
    {
        ApStatusDocument[] documents =
        [
            Invoice(1, 20, "OAK", total: 100m, dueDt: new(2026, 12, 20)),
            Invoice(2, 20, "OAK", total: 50m, dueDt: new(2026, 11, 20)),
            Invoice(3, 10, "MAPLE", total: 80m, dueDt: new(2026, 10, 1)),
            // paid in full on the as-of date
            Invoice(4, 10, "MAPLE", total: 40m),
            // a Debit Memo is a negative line in the bucket of its due date
            DebitMemo(5, 10, "MAPLE", total: -30m, dueDt: new(2026, 11, 20)),
            // 1,350,000 KRW stored as 999.00 USD; half is paid, so half the base amount counts
            Invoice(6, 10, "MAPLE", total: 1_350_000m, dueDt: new(2026, 8, 1), currency: "KRW", baseTotal: 999m),
            // dated after the as-of date
            Invoice(7, 10, "MAPLE", total: 70m, invoiceDt: new(2026, 12, 6)),
        ];
        ApStatusClearing[] clearings = [new(4, AsOf, 40m), new(6, AsOf, 675_000m)];

        var result = ApStatusReport.Lines(documents, clearings, AsOf, 30, "USD", Rounder);

        // USD: OAK −15 days, then 15 days MAPLE before OAK, then MAPLE 65 days
        result.Rows.Select(r => (r.CurrencyCode, r.Aging, r.Bucket, r.VendorName, r.DocumentId, r.BalAmt)).Should().Equal(
            ("KRW", 126, 4, "MAPLE", 6L, 675_000m),
            ("USD", -15, 0, "OAK", 1L, 100m),
            ("USD", 15, 1, "MAPLE", 5L, -30m),
            ("USD", 15, 1, "OAK", 2L, 50m),
            ("USD", 65, 3, "MAPLE", 3L, 80m));
        result.CurrencyTotals.Should().Equal(new ApStatusTotal("KRW", 1_350_000m, 675_000m), new ApStatusTotal("USD", 200m, 200m));
        // 200.00 USD + 999.00 × 675,000 / 1,350,000 = 499.50
        result.BaseTotal.Should().Be(new ApStatusTotal("USD", 1199m, 699.5m));
    }

    [Fact, Trait("Id", "MM-UT-974")]
    public void Lines_OfTheSameAgeAndVendor_GoByInvoiceDateThenNumber()
    {
        ApStatusDocument[] documents =
        [
            Invoice(1, 10, "MAPLE", invoiceDt: new(2026, 11, 3), dueDt: AsOf) with { InvoiceNo = "B" },
            Invoice(2, 10, "MAPLE", invoiceDt: new(2026, 11, 3), dueDt: AsOf) with { InvoiceNo = "A" },
            Invoice(3, 10, "MAPLE", invoiceDt: new(2026, 11, 1), dueDt: AsOf) with { InvoiceNo = "C" },
        ];

        ApStatusReport.Lines(documents, [], AsOf, 30, "USD", Rounder).Rows.Select(r => r.InvoiceNo).Should().Equal("C", "A", "B");
    }

    // MM-UC-022-T02: the totals are those of an aging analysis by the same rules (MM-BR-972: the buckets of SD-BR-802). An invoice
    // with a due date ages and is paid down the same way in the AR aging report, so its totals per currency and in the base
    // currency are the aging report's; each bucket's balance is the status lines of that bucket.
    [Fact, Trait("Id", "MM-UC-022-T02"), Trait("Id", "MM-UT-974"), Trait("Rule", "MM-BR-981")]
    public void TheTotals_AreThoseOfTheAgingAnalysis()
    {
        ApStatusDocument[] documents =
        [
            Invoice(1, 20, "OAK", total: 100m, dueDt: new(2026, 12, 20)),
            Invoice(2, 20, "OAK", total: 50m, dueDt: new(2026, 11, 20)),
            Invoice(3, 10, "MAPLE", total: 80m, dueDt: new(2026, 10, 1)),
            Invoice(4, 10, "MAPLE", total: 40m),
            Invoice(5, 10, "MAPLE", total: 90m, dueDt: new(2026, 5, 1)),
            Invoice(6, 10, "MAPLE", total: 1_350_000m, dueDt: new(2026, 8, 1), currency: "KRW", baseTotal: 999m),
            Invoice(7, 30, "PINE", total: 333.33m, dueDt: new(2026, 9, 30), currency: "KRW", baseTotal: 0.25m),
        ];
        ApStatusClearing[] clearings = [new(4, AsOf, 40m), new(6, AsOf, 675_000m), new(5, new(2026, 6, 1), 10m), new(3, AsOf.AddDays(1), 80m)];

        var status = ApStatusReport.Lines(documents, clearings, AsOf, 30, "USD", Rounder);
        var aging = ArAgingReport.Summarize(
            documents.Select(d => new ArAgingDocument(
                d.Id, d.VendorId, d.VendorName, "INV", d.InvoiceNo, d.InvoiceDt, d.DueDt, d.TotAmt, d.TotBaseAmt, d.CurrencyCode)),
            clearings.Select(c => new ArClearing(c.DocumentId, ArClearingKind.Receipt, c.ClsDt, c.Amount)), AsOf, 30, "USD", Rounder);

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

    [Fact, Trait("Id", "MM-UT-974")]
    public void Lines_OfNoOpenDocument_AreEmpty_WithZeroTotals()
    {
        var result = ApStatusReport.Lines([Invoice(1, 10, "MAPLE", total: 20m)], [new(1, AsOf, 20m)], AsOf, 30, "USD", Rounder);

        result.Rows.Should().BeEmpty();
        result.CurrencyTotals.Should().BeEmpty();
        result.BaseTotal.Should().Be(new ApStatusTotal("USD", 0m, 0m));
    }

    private static ApStatusDocument Invoice(
        long id, long vendorId, string name, decimal total = 100m, DateOnly? invoiceDt = null, DateOnly? dueDt = null, string currency = "USD",
        decimal? baseTotal = null) =>
        new(id, vendorId, name, "INV", "VI" + id, "R" + id, invoiceDt ?? new(2026, 11, 1), dueDt ?? invoiceDt ?? new(2026, 12, 1), total,
            baseTotal ?? total, currency);

    private static ApStatusDocument DebitMemo(
        long id, long vendorId, string name, decimal total = -100m, DateOnly? invoiceDt = null, DateOnly? dueDt = null) =>
        new(id, vendorId, name, ApStatusDocument.DebitMemoType, "VI" + id, "R" + id, invoiceDt ?? new(2026, 11, 1),
            dueDt ?? invoiceDt ?? new(2026, 11, 1), total, total, "USD");
}
