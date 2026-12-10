using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Open sales order report rules (SD-BR-960, SD-BR-961, SD-BR-981). Base currency USD (2 decimals), JPY has 0.</summary>
public class OpenSalesOrderReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("JPY", 0)]);
    private static readonly DateOnly Today = new(2026, 11, 5);

    [Fact, Trait("Id", "SD-UT-960"), Trait("Id", "SD-UC-006-T02"), Trait("Id", "SD-UC-007-T02")]
    public void Period_WithoutDates_IsTheLast7Days()
    {
        OpenSalesOrderReport.Period(null, null, Today).Should().Be((new DateOnly(2026, 10, 29), Today));
        OpenSalesOrderReport.Period(null, new DateOnly(2026, 10, 31), Today).Should().Be((new DateOnly(2026, 10, 24), new DateOnly(2026, 10, 31)));
        OpenSalesOrderReport.Period(new DateOnly(2026, 10, 1), null, Today).Should().Be((new DateOnly(2026, 10, 1), Today));
    }

    [Fact, Trait("Id", "SD-UT-960"), Trait("Id", "SD-UT-981")]
    public void Summarize_GivesEachCustomerItsOrderShippedAndRemainingAmounts_InTheBaseCurrency_ByName()
    {
        var lines = new[]
        {
            Line(1, 20, "BETA", "SO-2", qty: 10, prc: 100m, dcRate: -10m),
            Line(2, 20, "BETA", "SO-2", qty: 1, prc: 5m),
            // 3 × 1,000 JPY at 0.0067 = 20.10 USD, not yet shipped
            Line(3, 10, "ALPHA", "SO-1", qty: 3, prc: 1000m, currency: "JPY", rate: 0.0067m),
        };
        // 4 shipped from line 1 at the line price and discount, then 1 more at a lower price
        var shipments = new[] { Ship(1, 4, 100m, -10m), Ship(1, 1, 80m, -10m) };

        var rows = OpenSalesOrderReport.Summarize(lines, shipments, "USD", Rounder);

        rows.Select(r => (r.CustomerId, r.CustomerName, r.SoAmt, r.ShippedAmt, r.RemainAmt))
            .Should().Equal((10L, "ALPHA", 20.10m, 0m, 20.10m), (20L, "BETA", 905m, 432m, 473m));
    }

    [Fact, Trait("Id", "SD-UT-960")]
    public void Summarize_KeepsACustomerWhoseOrdersAreFullyShipped()
    {
        var rows = OpenSalesOrderReport.Summarize([Line(1, 10, "ALPHA", "SO-1", qty: 2, prc: 10m)], [Ship(1, 2, 10m, 0m)], "USD", Rounder);

        rows.Should().ContainSingle().Which.Should().Be(new OpenOrderCustomer(10, "ALPHA", 20m, 20m, 0m));
    }

    [Fact, Trait("Id", "SD-UT-961"), Trait("Id", "SD-UT-981")]
    public void Detail_ShowsTheLinesWithQtyToShip_NewestOrderFirst_WithTheRemainingAmountInTheBaseCurrency()
    {
        var lines = new[]
        {
            Line(1, 10, "ALPHA", "SO-1", qty: 5, prc: 10.555m, soDt: new DateOnly(2026, 11, 1)),
            Line(2, 10, "ALPHA", "SO-3", qty: 2, prc: 10m, soDt: new DateOnly(2026, 11, 3)),
            Line(3, 10, "ALPHA", "SO-2", qty: 4, prc: 1000m, soDt: new DateOnly(2026, 11, 3), currency: "JPY", rate: 0.0067m),
            Line(4, 10, "ALPHA", "SO-1", qty: 1, prc: 7m, soDt: new DateOnly(2026, 11, 1)),
        };
        var shipments = new[] { Ship(1, 2, 10.555m, 0m), Ship(4, 1, 7m, 0m) };

        var rows = OpenSalesOrderReport.Detail(lines, shipments, "USD", Rounder);

        // Line 4 is fully shipped. Line 1: 3 × 10.555 = 31.665 → 31.67; line 3: 4,000 JPY × 0.0067 = 26.80 USD
        rows.Select(r => (r.SoNo, r.SoQty, r.ShippedQty, r.RemainQty, r.SoPrc, r.CurrencyCode, r.RemainAmt))
            .Should().Equal(
                ("SO-2", 4m, 0m, 4m, 1000m, "JPY", 26.80m),
                ("SO-3", 2m, 0m, 2m, 10m, "USD", 20m),
                ("SO-1", 5m, 2m, 3m, 10.555m, "USD", 31.67m));
    }

    [Fact, Trait("Id", "SD-UT-961")]
    public void Detail_KeepsALineShippedOverItsQty_AsANegativeRemainder()
    {
        var rows = OpenSalesOrderReport.Detail([Line(1, 10, "ALPHA", "SO-1", qty: 2, prc: 10m)], [Ship(1, 3, 10m, 0m)], "USD", Rounder);

        rows.Should().ContainSingle().Which.Should().Match<OpenOrderDetail>(r => r.RemainQty == -1m && r.RemainAmt == -10m);
    }

    // A VAT-included order (BC-BR-544): 3 × 110 with VAT is 330, supply 300. The order amount is the supply amount, and a shipment
    // or the rest is cut to the same share, so a fully shipped order leaves nothing
    [Fact, Trait("Id", "SD-UT-960"), Trait("Id", "SD-UT-961"), Trait("Id", "SD-UT-981")]
    public void AVatIncludedOrder_CountsSupplyAmounts()
    {
        var line = Line(1, 10, "ALPHA", "SO-1", qty: 3, prc: 110m) with { SupplyAmt = 300m };

        var summary = OpenSalesOrderReport.Summarize([line], [Ship(1, 1, 110m, 0m)], "USD", Rounder);
        var detail = OpenSalesOrderReport.Detail([line], [Ship(1, 1, 110m, 0m)], "USD", Rounder);
        var shipped = OpenSalesOrderReport.Summarize([line], [Ship(1, 3, 110m, 0m)], "USD", Rounder);

        summary.Should().ContainSingle().Which.Should().Be(new OpenOrderCustomer(10, "ALPHA", 300m, 100m, 200m));
        detail.Should().ContainSingle().Which.RemainAmt.Should().Be(200m);
        shipped.Should().ContainSingle().Which.RemainAmt.Should().Be(0m);
    }

    // An order line stored before the supply amount existed has 0 there: it counts its amount
    [Fact, Trait("Id", "SD-UT-960"), Trait("Id", "SD-UT-981")]
    public void ALineWithoutASupplyAmount_CountsItsAmount()
    {
        var line = Line(1, 10, "ALPHA", "SO-1", qty: 2, prc: 25m) with { SupplyAmt = 0m };

        var rows = OpenSalesOrderReport.Summarize([line], [Ship(1, 1, 25m, 0m)], "USD", Rounder);

        rows.Should().ContainSingle().Which.Should().Be(new OpenOrderCustomer(10, "ALPHA", 50m, 25m, 25m));
    }

    private static OpenOrderLine Line(
        long id, long customerId, string customerName, string soNo, decimal qty, decimal prc, decimal dcRate = 0m, string currency = "USD",
        decimal rate = 1m, DateOnly? soDt = null)
    {
        // The stored line amount (SD-BR-005); without VAT included it is the supply amount
        var amount = Math.Round(qty * prc * (1 + dcRate / 100), Rounder.DecimalsOf(currency), MidpointRounding.AwayFromZero);
        return new(
            id, customerId, customerName, soNo, soDt ?? Today, Today.AddDays(10), "ITEM-" + id, "Item " + id, qty, prc, dcRate, amount, amount,
            currency, rate);
    }

    private static OpenOrderShipment Ship(long lineId, decimal qty, decimal prc, decimal dcRate) => new(lineId, qty, prc, dcRate);
}
