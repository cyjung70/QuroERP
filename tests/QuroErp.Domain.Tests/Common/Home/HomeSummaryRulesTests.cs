using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common.Home;

namespace QuroErp.Domain.Tests.Common.Home;

/// <summary>The home summary period and base currency amounts (TASK-CORE-039, app-shell.md 7.1).</summary>
public class HomeSummaryRulesTests
{
    private static readonly AmountRounder Rounder = new([new Currency("KRW", 0), new Currency("USD", 2)]);

    [Theory, Trait("Id", "CORE-039-UT-01")]
    [InlineData(2026, 12, 1, 2026, 12, 1)]
    [InlineData(2026, 12, 31, 2026, 12, 1)]
    [InlineData(2028, 2, 29, 2028, 2, 1)]
    [InlineData(2027, 1, 15, 2027, 1, 1)]
    public void Period_IsTheFirstOfTheMonthToToday(int year, int month, int day, int fromYear, int fromMonth, int fromDay)
    {
        var today = new DateOnly(year, month, day);

        HomeSummaryRules.Period(today).Should().Be((new DateOnly(fromYear, fromMonth, fromDay), today));
    }

    [Fact, Trait("Id", "CORE-039-UT-02")]
    public void OpenInvoiceBaseAmount_InKrw_RoundsEachInvoiceToNoDecimals_ThenAdds()
    {
        // USD 100 booked at 1,350.5 with 33.33 left: 135,050 × 33.33 ÷ 100 = 45,012.165 → 45,012; two shares of 0.4 round to 0 each
        HomeOpenInvoice[] invoices =
        [
            new(100m, 135_050m, 33.33m),
            new(10_000m, 10_000m, 2_500m),
            new(1m, 0.8m, 0.5m),
            new(1m, 0.8m, 0.5m),
        ];

        HomeSummaryRules.OpenInvoiceBaseAmount(invoices, "KRW", Rounder).Should().Be(47_512m);
    }

    [Fact, Trait("Id", "CORE-039-UT-03")]
    public void OpenInvoiceBaseAmount_InUsd_KeepsTwoDecimals_AndAZeroTotalCountsNothing()
    {
        // KRW 10,000 booked at 7.41 with 3,333 left: 7.41 × 3,333 ÷ 10,000 = 2.469753 → 2.47
        HomeOpenInvoice[] invoices = [new(10_000m, 7.41m, 3_333m), new(50m, 50m, 12.34m), new(0m, 0m, 0m)];

        HomeSummaryRules.OpenInvoiceBaseAmount(invoices, "USD", Rounder).Should().Be(14.81m);
    }

    [Theory, Trait("Id", "CORE-039-UT-04")]
    [InlineData("KRW", 1_234.5, 1_235)]
    [InlineData("USD", 99.995, 100.00)]
    [InlineData("USD", 12.344, 12.34)]
    public void BaseAmount_RoundsHalfUpToTheBaseCurrencyDecimals(string baseCurrency, double amount, double expected)
    {
        HomeSummaryRules.BaseAmount((decimal)amount, baseCurrency, Rounder).Should().Be((decimal)expected);
    }
}
