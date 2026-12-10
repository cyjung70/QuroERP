using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Lost sales order report rules (SD-BR-962, SD-BR-963, SD-BR-981). Base currency USD (2 decimals), JPY has 0.</summary>
public class LostSalesOrderReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("JPY", 0)]);
    private static readonly DateOnly Today = new(2026, 11, 5);

    [Fact, Trait("Id", "SD-UT-962"), Trait("Id", "SD-UC-008-T02"), Trait("Id", "SD-UC-009-T02")]
    public void Period_WithoutDates_IsTheLast7Days()
    {
        LostSalesOrderReport.Period(null, null, Today).Should().Be((new DateOnly(2026, 10, 29), Today));
        LostSalesOrderReport.Period(null, new DateOnly(2026, 10, 31), Today).Should().Be((new DateOnly(2026, 10, 24), new DateOnly(2026, 10, 31)));
        LostSalesOrderReport.Period(new DateOnly(2026, 10, 1), null, Today).Should().Be((new DateOnly(2026, 10, 1), Today));
    }

    [Fact, Trait("Id", "SD-UT-962"), Trait("Id", "SD-UT-981")]
    public void Summarize_GivesEachItemClassItsOrderShippedAndLostQtyAndAmounts_InTheBaseCurrency()
    {
        var lines = new[]
        {
            Line(1, "HW", "BOLT", "SO-2", qty: 10, prc: 100m, dcRate: -10m),
            Line(2, "HW", "NUT", "SO-2", qty: 1, prc: 5m),
            // 3 × 1,000 JPY at 0.0067 = 20.10 USD, not shipped
            Line(3, "EL", "CABLE", "SO-1", qty: 3, prc: 1000m, currency: "JPY", rate: 0.0067m),
            Line(4, null, "MISC", "SO-3", qty: 1, prc: 7m),
        };
        // 4 shipped from line 1 at the line price and discount, then 1 more at a lower price; line 2 and 4 shipped in full
        var shipments = new[] { Ship(1, 4, 100m, -10m), Ship(1, 1, 80m, -10m), Ship(2, 1, 5m, 0m), Ship(4, 1, 7m, 0m) };

        var rows = LostSalesOrderReport.Summarize(lines, shipments, "USD", Rounder);

        // HW: 900 + 5 ordered; 360 + 72 + 5 shipped; 5 × 90 = 450 lost. Lines without a class come last
        rows.Select(r => (r.ItemClass, r.SoQty, r.SoAmt, r.SalesQty, r.SalesAmt, r.LostQty, r.LostAmt))
            .Should().Equal(
                ("EL", 3m, 20.10m, 0m, 0m, 3m, 20.10m),
                ("HW", 11m, 905m, 6m, 437m, 5m, 450m),
                (null, 1m, 7m, 1m, 7m, 0m, 0m));
    }

    // A line shipped over its qty is not lost: its negative remainder does not cut the class's lost qty (SD-BR-962)
    [Fact, Trait("Id", "SD-UT-962")]
    public void Summarize_CountsOnlyLinesWithQtyLeft_AsLost()
    {
        var rows = LostSalesOrderReport.Summarize(
            [Line(1, "HW", "BOLT", "SO-1", qty: 2, prc: 10m), Line(2, "HW", "NUT", "SO-1", qty: 5, prc: 1m)],
            [Ship(1, 3, 10m, 0m), Ship(2, 1, 1m, 0m)], "USD", Rounder);

        rows.Should().ContainSingle().Which.Should().Be(new LostOrderClass("HW", 7m, 25m, 4m, 31m, 4m, 4m));
    }

    [Fact, Trait("Id", "SD-UT-963"), Trait("Id", "SD-UT-981")]
    public void Detail_ShowsTheLinesWithQtyLeft_ByClassItemAndOrder_WithTheLostAmountInTheBaseCurrency()
    {
        var lines = new[]
        {
            Line(1, "HW", "NUT", "SO-1", qty: 5, prc: 10.555m),
            Line(2, "HW", "BOLT", "SO-3", qty: 2, prc: 10m),
            Line(3, "EL", "CABLE", "SO-2", qty: 4, prc: 1000m, currency: "JPY", rate: 0.0067m),
            Line(4, "HW", "BOLT", "SO-1", qty: 1, prc: 7m),
            Line(5, null, "MISC", "SO-4", qty: 1, prc: 3m),
            Line(6, "HW", "BOLT", "SO-2", qty: 1, prc: 7m),
        };
        var shipments = new[] { Ship(1, 2, 10.555m, 0m), Ship(4, 1, 7m, 0m), Ship(6, 2, 7m, 0m) };

        var rows = LostSalesOrderReport.Detail(lines, shipments, "USD", Rounder);

        // Lines 4 and 6 are fully or over shipped. Line 1: 3 × 10.555 = 31.665 → 31.67; line 3: 4,000 JPY × 0.0067 = 26.80 USD
        rows.Select(r => (r.ItemClass, r.ItemCd, r.SoNo, r.SoQty, r.ShippedQty, r.LostQty, r.SoPrc, r.CurrencyCode, r.LostAmt))
            .Should().Equal(
                ("EL", "CABLE", "SO-2", 4m, 0m, 4m, 1000m, "JPY", 26.80m),
                ("HW", "BOLT", "SO-3", 2m, 0m, 2m, 10m, "USD", 20m),
                ("HW", "NUT", "SO-1", 5m, 2m, 3m, 10.555m, "USD", 31.67m),
                (null, "MISC", "SO-4", 1m, 0m, 1m, 3m, "USD", 3m));
        rows[0].OnhandQty.Should().Be(12m);
    }

    // The detail's lost columns add up to the summary's for the same lines
    [Fact, Trait("Id", "SD-UT-962"), Trait("Id", "SD-UT-963")]
    public void TheDetailsLostTotals_MatchTheSummary()
    {
        var lines = new[]
        {
            Line(1, "HW", "BOLT", "SO-1", qty: 7, prc: 3.333m, dcRate: -5m),
            Line(2, "HW", "NUT", "SO-2", qty: 3, prc: 1000m, currency: "JPY", rate: 0.0067m),
        };
        var shipments = new[] { Ship(1, 2, 3.333m, -5m) };

        var summary = LostSalesOrderReport.Summarize(lines, shipments, "USD", Rounder).Single();
        var detail = LostSalesOrderReport.Detail(lines, shipments, "USD", Rounder);

        (detail.Sum(d => d.LostQty), detail.Sum(d => d.LostAmt)).Should().Be((summary.LostQty, summary.LostAmt));
    }

    // A VAT-included order (BC-BR-544): 3 × 110 with VAT is 330, supply 300. Each amount is cut to the supply share
    [Fact, Trait("Id", "SD-UT-962"), Trait("Id", "SD-UT-963"), Trait("Id", "SD-UT-981")]
    public void AVatIncludedOrder_CountsSupplyAmounts()
    {
        var line = Line(1, "HW", "BOLT", "SO-1", qty: 3, prc: 110m) with { SupplyAmt = 300m };

        var summary = LostSalesOrderReport.Summarize([line], [Ship(1, 1, 110m, 0m)], "USD", Rounder);
        var detail = LostSalesOrderReport.Detail([line], [Ship(1, 1, 110m, 0m)], "USD", Rounder);

        summary.Should().ContainSingle().Which.Should().Be(new LostOrderClass("HW", 3m, 300m, 1m, 100m, 2m, 200m));
        detail.Should().ContainSingle().Which.LostAmt.Should().Be(200m);
    }

    // An order line stored before the supply amount existed has 0 there: it counts its amount
    [Fact, Trait("Id", "SD-UT-962"), Trait("Id", "SD-UT-981")]
    public void ALineWithoutASupplyAmount_CountsItsAmount()
    {
        var line = Line(1, "HW", "BOLT", "SO-1", qty: 2, prc: 25m) with { SupplyAmt = 0m };

        var rows = LostSalesOrderReport.Summarize([line], [Ship(1, 1, 25m, 0m)], "USD", Rounder);

        rows.Should().ContainSingle().Which.Should().Be(new LostOrderClass("HW", 2m, 50m, 1m, 25m, 1m, 25m));
    }

    private static LostOrderLine Line(
        long id, string? itemClass, string itemCd, string soNo, decimal qty, decimal prc, decimal dcRate = 0m, string currency = "USD",
        decimal rate = 1m)
    {
        // The stored line amount (SD-BR-005); without VAT included it is the supply amount
        var amount = Math.Round(qty * prc * (1 + dcRate / 100), Rounder.DecimalsOf(currency), MidpointRounding.AwayFromZero);
        return new(
            id, itemClass, itemCd, "Item " + itemCd, soNo, "CUSTOMER " + id, Today, Today.AddDays(10), 12m, qty, prc, dcRate, amount, amount,
            currency, rate);
    }

    private static OpenOrderShipment Ship(long lineId, decimal qty, decimal prc, decimal dcRate) => new(lineId, qty, prc, dcRate);
}
