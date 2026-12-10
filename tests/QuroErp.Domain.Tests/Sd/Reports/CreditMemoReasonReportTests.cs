using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Credit Memo reason report rules (SD-BR-964, SD-BR-208, SD-BR-981). Base currency USD (2 decimals), JPY has 0.</summary>
public class CreditMemoReasonReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("JPY", 0)]);
    private static readonly DateOnly Today = new(2026, 12, 9);

    [Fact, Trait("Id", "SD-UT-964"), Trait("Id", "SD-UC-010-T02")]
    public void Period_WithoutDates_IsTheLast60Days()
    {
        CreditMemoReasonReport.Period(null, null, Today).Should().Be((new DateOnly(2026, 10, 10), Today));
        CreditMemoReasonReport.Period(null, new DateOnly(2026, 11, 30), Today).Should().Be((new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 30)));
        CreditMemoReasonReport.Period(new DateOnly(2026, 1, 1), null, Today).Should().Be((new DateOnly(2026, 1, 1), Today));
    }

    [Fact, Trait("Id", "SD-UT-964"), Trait("Id", "SD-UT-981")]
    public void Summarize_CountsEachReasonPerCustomer_AndShowsTheSupplyAmountPositive_InTheBaseCurrency_ByName()
    {
        var memos = new[]
        {
            Memo(1, 20, "BETA", supply: -100m, reasons: [1, 4]),
            Memo(2, 20, "BETA", supply: -50.5m, reasons: [1]),
            // 3,000 JPY at 0.0067 = 20.10 USD
            Memo(3, 10, "ALPHA", supply: -3000m, currency: "JPY", rate: 0.0067m, reasons: [8]),
        };

        var rows = CreditMemoReasonReport.Summarize(memos, "USD", Rounder);

        rows.Select(r => (r.CustomerId, r.CustomerName, r.CmAmt)).Should().Equal((10L, "ALPHA", 20.10m), (20L, "BETA", 150.5m));
        rows[0].ReasonCounts.Should().Equal(0, 0, 0, 0, 0, 0, 0, 1);
        rows[1].ReasonCounts.Should().Equal(2, 0, 0, 1, 0, 0, 0, 0);
    }

    // SD-BR-208: zero or more reasons. A Credit Memo without a reason counts in no reason column but still in the amount
    [Fact, Trait("Id", "SD-UT-208"), Trait("Id", "SD-UT-964")]
    public void Summarize_CountsACreditMemoWithoutReasons_OnlyInTheAmount_AndOneWithEveryReason_InEachColumn()
    {
        var rows = CreditMemoReasonReport.Summarize(
            [Memo(1, 10, "ALPHA", supply: -10m, reasons: []), Memo(2, 10, "ALPHA", supply: -5m, reasons: [1, 2, 3, 4, 5, 6, 7, 8])],
            "USD", Rounder);

        rows.Should().ContainSingle().Which.Should().Match<CreditMemoReasonCustomer>(r => r.CmAmt == 15m);
        rows[0].ReasonCounts.Should().Equal(1, 1, 1, 1, 1, 1, 1, 1);
    }

    // SD-BR-981: the supply amount, without tax; a migrated Credit Memo without a supply amount counts its total
    [Fact, Trait("Id", "SD-UT-981")]
    public void Summarize_UsesTheSupplyAmountWithoutTax_OrTheTotalWhenNoSupplyAmountWasStored()
    {
        var rows = CreditMemoReasonReport.Summarize(
            [Memo(1, 10, "ALPHA", supply: -100m, total: -110m, reasons: [2]), Memo(2, 10, "ALPHA", supply: 0m, total: -40m, reasons: [2])],
            "USD", Rounder);

        rows.Should().ContainSingle().Which.CmAmt.Should().Be(140m);
    }

    [Fact, Trait("Id", "SD-UT-964")]
    public void Summarize_OfNoCreditMemos_IsEmpty() =>
        CreditMemoReasonReport.Summarize([], "USD", Rounder).Should().BeEmpty();

    private static CreditMemoReasonMemo Memo(
        long id, long customerId, string name, decimal supply, int[] reasons, decimal? total = null, string currency = "USD", decimal rate = 1m)
    {
        bool R(int n) => reasons.Contains(n);
        return new(id, customerId, name, R(1), R(2), R(3), R(4), R(5), R(6), R(7), R(8), supply, total ?? supply, currency, rate);
    }
}
