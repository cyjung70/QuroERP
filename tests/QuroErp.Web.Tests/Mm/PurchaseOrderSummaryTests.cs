using System.Globalization;
using FluentAssertions;
using Microsoft.Extensions.Localization;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>
/// Line summary and receipt progress of the purchase order (TASK-CORE-123, entry-frame.md 5.1·5.2): ordered quantity,
/// received n / m (p%) and amount in the document decimals.
/// </summary>
public class PurchaseOrderSummaryTests
{
    private static readonly PurchaseOrderDecimals Usd = new("USD", 2, 2, 0, PurchaseOrderCalculator.HalfUp, PurchaseOrderCalculator.LineMode, "USD", 2);

    [Fact]
    public void Of_SumsQuantityReceivedAndAmount_WithThePercentReceived()
    {
        PurchaseOrderLine[] lines =
        [
            new() { PoQty = 400m, ReceivedQty = 100m, PoAmt = 360.00m },
            new() { PoQty = 200m, ReceivedQty = 0m, PoAmt = 200.00m },
        ];

        var stats = PurchaseOrderSummary.Of(lines, Usd, CultureInfo.InvariantCulture, new KeyLocalizer());

        stats.Select(s => s.Id).Should().Equal("qty", "received", "amount");
        stats[0].Should().Be(new LineStat("qty", "Mm.PurchaseOrder.SummaryQty", "600"));
        stats[1].Value.Should().Be("100 / 600 (17%)");
        stats[2].Value.Should().Be("560.00 USD");
    }

    [Fact]
    public void Of_NoLines_IsZeroWithoutDividingByZero()
    {
        var stats = PurchaseOrderSummary.Of([], Usd, CultureInfo.InvariantCulture, new KeyLocalizer());

        stats[1].Value.Should().Be("0 / 0 (0%)");
        stats[2].Value.Should().Be("0.00 USD");
    }

    [Fact]
    public void Progress_IsReceivedOverOrdered()
    {
        PurchaseOrderSummary.Progress(new PurchaseOrderLine { PoQty = 600m, ReceivedQty = 250m }, Usd, CultureInfo.InvariantCulture)
            .Should().Be("250 / 600");
    }

    private sealed class KeyLocalizer : IStringLocalizer
    {
        public LocalizedString this[string name] => new(name, name);

        public LocalizedString this[string name, params object[] arguments] => new(name, name);

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}
