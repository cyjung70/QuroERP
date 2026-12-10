using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>
/// Monthly average sales report rules (SD-BR-951, SD-BR-967, SD-BR-968, SD-BR-981). Report date 2026-12-09, base currency USD
/// (2 decimals), EUR at 1.1, SD qty 2 decimals.
/// </summary>
public class MonthlyAverageSalesReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("EUR", 2)]);
    private static readonly DateOnly ReportDt = new(2026, 12, 9);

    // HW: BOLT 2 today, 3 on 11-20, 5 on 03-01, 10 last year on 12-20; NUT a Credit Memo of −1 on 12-01. FR: 4 in EUR on 10-15.
    // An item without a class on 06-01 stored before the supply amount existed. A line one day before the last 365 days.
    private static readonly MonthlyAverageSalesLine[] Lines =
    [
        Line(new(2026, 12, 9), 1, "BOLT", "HW", 2m, 20m),
        Line(new(2026, 11, 20), 1, "BOLT", "HW", 3m, 30m),
        Line(new(2026, 3, 1), 1, "BOLT", "HW", 5m, 50m),
        Line(new(2025, 12, 20), 1, "BOLT", "HW", 10m, 100m),
        Line(new(2026, 12, 1), 2, "NUT", "HW", -1m, -10m),
        Line(new(2026, 10, 15), 3, "APPLE", "FR", 4m, 100m, "EUR", 1.1m),
        new(new(2026, 6, 1), 4, "MISC", "Misc", null, 1m, 0m, 5m, "USD", 1m),
        Line(new(2025, 12, 9), 1, "BOLT", "HW", 99m, 990m),
    ];

    [Fact, Trait("Id", "SD-UT-967"), Trait("Id", "SD-UC-023-T02")]
    public void Period_IsJanuaryFirstOrTheLast365Days_WhicheverIsEarlier_ToTheReportDate()
    {
        MonthlyAverageSalesReport.Period(ReportDt).Should().Be((new DateOnly(2025, 12, 10), ReportDt));
        // In a year of 365 days the last 365 days start before January 1; on December 31 of a leap year January 1 is earlier
        MonthlyAverageSalesReport.Period(new DateOnly(2028, 12, 31)).Should().Be((new DateOnly(2028, 1, 1), new DateOnly(2028, 12, 31)));
        MonthlyAverageSalesReport.WindowStart(ReportDt, 14).Should().Be(new DateOnly(2026, 11, 26));
    }

    [Fact, Trait("Id", "SD-UT-967")]
    public void AverageDays_CountsFromTheFirstInvoice_AtMost365_AndIs0WithoutAnInvoice()
    {
        MonthlyAverageSalesReport.AverageDays(ReportDt, new DateOnly(2020, 1, 1)).Should().Be(365);
        MonthlyAverageSalesReport.AverageDays(ReportDt, new DateOnly(2026, 11, 10)).Should().Be(30);
        // The first invoice on the report date counts one day, not 0 (AS IS divided by 0)
        MonthlyAverageSalesReport.AverageDays(ReportDt, ReportDt).Should().Be(1);
        MonthlyAverageSalesReport.AverageDays(ReportDt, null).Should().Be(0);
    }

    [Fact, Trait("Id", "SD-UT-967"), Trait("Id", "SD-UT-951"), Trait("Id", "SD-UT-981"), Trait("Rule", "SD-BR-967")]
    public void Summary_GivesEachClassThisYear_TheAverage_AndTheWindows_InTheBaseCurrency_ByClass()
    {
        var rows = MonthlyAverageSalesReport.Build(Lines, ReportDt, new DateOnly(2020, 1, 1), detail: false, "USD", Rounder, 2);

        rows.Select(r => r.ItemClass).Should().Equal("FR", "HW", null);
        rows.Should().OnlyContain(r => r.ItemId == null && r.ItemCd == null);
        var hw = rows[1];
        // This year 2 + 3 + 5 − 1; the windows 14: 2 − 1, 30/60/90: 2 + 3 − 1, 365: also last year's 10, not the 99 a day before
        (hw.ThisYearQty, hw.ThisYearAmt, hw.Qty14, hw.Amt14, hw.Qty30, hw.Amt30, hw.Qty60, hw.Qty90, hw.Qty365, hw.Amt365)
            .Should().Be((9m, 90m, 1m, 10m, 4m, 40m, 4m, 4m, 19m, 190m));
        // 19 ÷ 365 × 30 = 1.5616…; 190 ÷ 365 × 30 = 15.616…
        (hw.AvgQty, hw.AvgAmt).Should().Be((1.56m, 15.62m));
        // 100 EUR at 1.1 = 110 USD, in the 60-day window but not the 30-day one
        var fr = rows[0];
        (fr.ThisYearAmt, fr.Amt30, fr.Amt60, fr.Amt365).Should().Be((110m, 0m, 110m, 110m));
        // A line without a supply amount counts its amount
        (rows[2].ThisYearQty, rows[2].ThisYearAmt).Should().Be((1m, 5m));
    }

    [Fact, Trait("Id", "SD-UT-967"), Trait("Rule", "SD-BR-967")]
    public void Average_DividesByTheDaysSinceTheFirstInvoice_AndIs0WithoutOne()
    {
        var since30Days = MonthlyAverageSalesReport.Build(Lines, ReportDt, new DateOnly(2026, 11, 10), false, "USD", Rounder, 2);
        var noInvoice = MonthlyAverageSalesReport.Build(Lines, ReportDt, null, false, "USD", Rounder, 2);

        // 30 days: the average is the 365-day sum ÷ 30 × 30
        (since30Days[1].AvgQty, since30Days[1].AvgAmt).Should().Be((19m, 190m));
        noInvoice.Should().OnlyContain(r => r.AvgQty == 0m && r.AvgAmt == 0m);
    }

    [Fact, Trait("Id", "SD-UT-968"), Trait("Rule", "SD-BR-968")]
    public void Detail_GivesEachItemTheSameColumns_ByItemCode_AndAddsUpToItsClass()
    {
        var hwLines = Lines.Where(l => l.Class == "HW").ToList();

        var items = MonthlyAverageSalesReport.Build(hwLines, ReportDt, new DateOnly(2020, 1, 1), detail: true, "USD", Rounder, 2);
        var summary = MonthlyAverageSalesReport.Build(hwLines, ReportDt, new DateOnly(2020, 1, 1), detail: false, "USD", Rounder, 2);

        items.Select(r => (r.ItemCd, r.ItemId, r.ItemClass, r.ThisYearQty, r.Qty14, r.Qty365, r.Amt365))
            .Should().Equal(("BOLT", 1L, "HW", 10m, 2m, 20m, 200m), ("NUT", 2L, "HW", -1m, -1m, -1m, -10m));
        items[0].ItemName.Should().Be("BOLT name");
        // Each window of the items adds up to the class row
        items.Sum(r => r.ThisYearAmt).Should().Be(summary.Single().ThisYearAmt);
        items.Sum(r => r.Amt365).Should().Be(summary.Single().Amt365);
    }

    private static MonthlyAverageSalesLine Line(
        DateOnly dnDt, long itemId, string itemCd, string? itemClass, decimal qty, decimal supplyAmt, string currency = "USD",
        decimal rate = 1m) =>
        new(dnDt, itemId, itemCd, itemCd + " name", itemClass, qty, supplyAmt, supplyAmt, currency, rate);
}
