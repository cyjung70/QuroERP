using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Mm.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Monthly report rules (SD-UC-043): the periods, the flow sums, the balances and the inventory (SD-BR-811, SD-BR-801, MM-BR-971).</summary>
public class MonthlyReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);
    private static readonly MonthlyPeriods Periods = new(new DateOnly(2026, 12, 15));

    // AR: invoice 1 (500, Oct 2) with 160 + 10 discount received Nov 20 and the Credit Memo's 20 applied Dec 3; Credit Memo 2 (−20,
    // Nov 10); KRW invoice 3 (1,350,000 = 999.00 USD, Dec 1) with 675,000 received Dec 10; invoice 4 dated after the as-of date
    private static readonly ArAgingDocument[] ArDocuments =
    [
        new(1, 10, "ALPHA TRADING", "IV", "DN0000001", new(2026, 10, 2), new(2026, 11, 1), 500m, 500m, "USD"),
        new(2, 10, "ALPHA TRADING", "CM", "CM2611000001", new(2026, 11, 10), null, -20m, -20m, "USD"),
        new(3, 20, "BETA STORES", "IV", "DN0000003", new(2026, 12, 1), new(2026, 12, 31), 1_350_000m, 999m, "KRW"),
        new(4, 20, "BETA STORES", "IV", "DN0000004", new(2026, 12, 20), new(2027, 1, 20), 80m, 80m, "USD"),
    ];

    private static readonly ArClearing[] ArClearings =
    [
        new(1, ArClearingKind.Receipt, new(2026, 11, 20), 170m),
        new(1, ArClearingKind.CreditApplied, new(2026, 12, 3), 20m),
        new(2, ArClearingKind.CreditUsed, new(2026, 12, 3), 20m),
        new(3, ArClearingKind.Receipt, new(2026, 12, 10), 675_000m),
    ];

    // AP: invoice 1 (300, Oct 20) with 100 paid Nov 5 and 200 Dec 2; Debit Memo 2 (−50, Nov 25); KRW invoice 3 (135,000 = 99.90 USD, Dec 4)
    private static readonly ApStatusDocument[] ApDocuments =
    [
        new(1, 7, "ACME SUPPLY", "INV", "VI2610000001", "A-1", new(2026, 10, 20), new(2026, 11, 20), 300m, 300m, "USD"),
        new(2, 7, "ACME SUPPLY", "DM", "VD2611000001", "A-2", new(2026, 11, 25), new(2026, 11, 25), -50m, -50m, "USD"),
        new(3, 8, "BOLT PARTS", "INV", "VI2612000001", "B-1", new(2026, 12, 4), new(2027, 1, 4), 135_000m, 99.9m, "KRW"),
    ];

    private static readonly ApStatusClearing[] ApClearings = [new(1, new(2026, 11, 5), 100m), new(1, new(2026, 12, 2), 200m)];

    private static readonly MonthlyFlow[] Flows =
    [
        new(MonthlyItem.Invoice, new(2026, 3, 2), 400m, 400m, 400m, 1m),
        new(MonthlyItem.Invoice, new(2026, 10, 2), 500m, 500m, 500m, 1m),
        new(MonthlyItem.Invoice, new(2026, 12, 1), 1_350_000m, 1_350_000m, 999m, 0.00074m),
        new(MonthlyItem.CreditMemo, new(2026, 11, 10), -20m, -20m, -20m, 1m),
        new(MonthlyItem.AppliedCredit, new(2026, 12, 3), 20m, -20m, -20m, 1m),
        new(MonthlyItem.GoodsReceipt, new(2026, 10, 20), 300m, 300m, 300m, 1m),
        new(MonthlyItem.GoodsReceipt, new(2026, 12, 4), 135_000m, 135_000m, 99.9m, 0.00074m),
        new(MonthlyItem.Payment, new(2026, 11, 5), 100m, 0m, 0m, 1m),
        new(MonthlyItem.Payment, new(2026, 12, 2), 200m, 0m, 0m, 1m),
        new(MonthlyItem.Receipt, new(2026, 11, 20), 160m, 0m, 0m, 1m),
        new(MonthlyItem.Receipt, new(2026, 12, 10), 675_000m, 0m, 0m, 0.00074m),
    ];

    private static readonly MonthlyInventory[] Inventory =
        [new("202610", 1_000m), new("202611", 700m), new("202611", 450.5m), new("202612", 90m)];

    private static IReadOnlyList<MonthlyRow> Build(DateOnly? asOf = null) => MonthlyReport.Build(
        asOf is { } d ? new MonthlyPeriods(d) : Periods, Flows, ArDocuments, ArClearings, ApDocuments, ApClearings, Inventory, "USD",
        Rounder);

    private static MonthlyValues Of(IReadOnlyList<MonthlyRow> rows, MonthlyItem item) => rows.Single(r => r.Item == item).Values;

    [Fact, Trait("Id", "SD-UT-811"), Trait("Rule", "SD-BR-811")]
    public void ThePeriods_AreThisYear_TheMonthBeforeLast_LastMonth_AndThisMonthUpToTheAsOfDate()
    {
        (Periods.YearFrom, Periods.M2From, Periods.M2To, Periods.PrevFrom, Periods.PrevTo, Periods.ThisFrom, Periods.From).Should().Be(
            (new DateOnly(2026, 1, 1), new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), new DateOnly(2026, 11, 1),
                new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 1), new DateOnly(2026, 1, 1)));

        var february = new MonthlyPeriods(new DateOnly(2027, 2, 28));
        (february.M2From, february.M2To, february.PrevTo, february.From).Should().Be(
            (new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 31), new DateOnly(2026, 12, 1)));
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Rule", "SD-BR-811")]
    public void TheRows_AreInTheOrderOfTheReport()
    {
        Build().Select(r => r.Item).Should().Equal(
            MonthlyItem.Sales, MonthlyItem.Invoice, MonthlyItem.CreditMemo, MonthlyItem.AppliedCredit, MonthlyItem.GoodsReceipt,
            MonthlyItem.ApBalance, MonthlyItem.Payment, MonthlyItem.Inventory, MonthlyItem.ArBalance, MonthlyItem.Receipt);
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Id", "SD-UC-043-T01"), Trait("Rule", "SD-BR-811")]
    public void Sales_IsInvoicesPlusCreditMemos_InTheBaseCurrency()
    {
        var rows = Build();

        Of(rows, MonthlyItem.Invoice).Should().Be(new MonthlyValues(1_899m, 500m, 0m, 999m));
        Of(rows, MonthlyItem.CreditMemo).Should().Be(new MonthlyValues(-20m, 0m, -20m, 0m));
        Of(rows, MonthlyItem.Sales).Should().Be(new MonthlyValues(1_879m, 500m, -20m, 999m));
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Rule", "SD-BR-811")]
    public void TheOtherFlows_AreSummedByTheirDate_InTheBaseCurrency()
    {
        var rows = Build();

        // The applied credit counts by its line date, in the share of the Credit Memo's base total
        Of(rows, MonthlyItem.AppliedCredit).Should().Be(new MonthlyValues(20m, 0m, 0m, 20m));
        Of(rows, MonthlyItem.GoodsReceipt).Should().Be(new MonthlyValues(399.9m, 300m, 0m, 99.9m));
        Of(rows, MonthlyItem.Payment).Should().Be(new MonthlyValues(300m, 0m, 100m, 200m));
        // 675,000 KRW at 0.00074 = 499.50 USD
        Of(rows, MonthlyItem.Receipt).Should().Be(new MonthlyValues(659.5m, 0m, 160m, 499.5m));
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Id", "SD-UT-801"), Trait("Rule", "SD-BR-801")]
    public void TheArBalance_IsTheBalanceAtEachMonthEnd_AndOnTheAsOfDate()
    {
        // Oct 31: 500. Nov 30: 500 − 170 − 20 = 310. Dec 15: 310 − 20 + 20 (the Credit Memo used) + 999 × 675,000 / 1,350,000 = 809.50
        Of(Build(), MonthlyItem.ArBalance).Should().Be(new MonthlyValues(809.5m, 500m, 310m, 809.5m));
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Id", "SD-UC-043-T02"), Trait("Rule", "SD-BR-801")]
    public void TheArBalance_IsTheBaseTotalOfTheArAging_OfTheSameDate()
    {
        var rows = Build();

        foreach (var (day, value) in new[]
                 {
                     (Periods.M2To, Of(rows, MonthlyItem.ArBalance).M2Month), (Periods.PrevTo, Of(rows, MonthlyItem.ArBalance).PrevMonth),
                     (Periods.AsOf, Of(rows, MonthlyItem.ArBalance).ThisMonth),
                 })
        {
            var aging = ArAgingReport.Summarize(ArDocuments.Where(d => d.DnDt <= day), ArClearings, day, 30, "USD", Rounder);
            value.Should().Be(aging.BaseTotal.BalAmt, day.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Id", "MM-UT-971"), Trait("Rule", "MM-BR-971")]
    public void TheApBalance_IsTheBalanceAtEachMonthEnd_AndOnTheAsOfDate()
    {
        // Oct 31: 300. Nov 30: 300 − 100 − 50 = 150. Dec 15: 150 − 200 + 99.90 = 49.90
        Of(Build(), MonthlyItem.ApBalance).Should().Be(new MonthlyValues(49.9m, 300m, 150m, 49.9m));
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Id", "SD-UC-043-T03"), Trait("Rule", "MM-BR-971")]
    public void TheApBalance_IsTheBaseTotalOfTheApStatus_OfTheSameDate()
    {
        var rows = Build();

        foreach (var (day, value) in new[]
                 {
                     (Periods.M2To, Of(rows, MonthlyItem.ApBalance).M2Month), (Periods.PrevTo, Of(rows, MonthlyItem.ApBalance).PrevMonth),
                     (Periods.AsOf, Of(rows, MonthlyItem.ApBalance).ThisMonth),
                 })
        {
            var status = ApStatusReport.Lines(ApDocuments, ApClearings, day, 30, "USD", Rounder);
            value.Should().Be(status.BaseTotal.BalAmt, day.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Id", "SD-UC-043-T04"), Trait("Rule", "SD-BR-811")]
    public void TheInventory_IsTheSumOfTheMonthsInventoryAmounts()
    {
        Of(Build(), MonthlyItem.Inventory).Should().Be(new MonthlyValues(90m, 1_000m, 1_150.5m, 90m));
    }

    [Fact, Trait("Id", "SD-UT-811"), Trait("Rule", "SD-BR-811")]
    public void InJanuary_TheYearStartsAgain_AndTheMonthsAreOfLastYear()
    {
        var rows = Build(new DateOnly(2027, 1, 10));

        Of(rows, MonthlyItem.Invoice).Should().Be(new MonthlyValues(0m, 0m, 999m, 0m));
        Of(rows, MonthlyItem.Inventory).Should().Be(new MonthlyValues(0m, 1_150.5m, 90m, 0m));
    }
}
