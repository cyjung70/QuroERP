using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.Quotations;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Domain.Tests.Sd.Quotations;

/// <summary>Quotation rules (SD-UC-053, docs/business-rules/SD/quotation.md).</summary>
public class QuotationRulesTests
{
    private static readonly DateOnly Today = new(2026, 11, 20);

    [Fact, Trait("Id", "SD-UT-651"), Trait("Rule", "SD-BR-651")]
    public void Lines_AreComputedAsOnASalesOrder_AndAQuotationRateIsKept()
    {
        var rounder = new AmountRounder([new Currency("USD", 2)]);
        var decimals = new DecimalPolicy(
            "US", [new DecimalSetting(DecimalModule.Sd, 0, RoundingMode.HalfUp)], [new CountryDecimal("US", DecimalModule.Sd, 2)],
            new Dictionary<string, string?> { ["USD"] = "US" });
        var masters = new SalesOrderMasters(
            new Dictionary<long, string> { [1] = "INVENTORY" }, new Dictionary<string, decimal> { ["A"] = -10m },
            new Dictionary<long, TaxCodeRate> { [10] = new(10, 10m, false) });

        var (lines, totals) = SalesOrderEntryRules.CalculateLines(
            "USD", 1m,
            [new(null, 1, null, 10m, 100m, "A", 10), new(null, 1, null, 2m, 50m, "GONE", 10, QuotationLineId: 7, QuotationDcRate: -20m)],
            masters, new SalesOrderSettings("USD", TaxCalcMode.Document), rounder, decimals);

        lines.Select(l => (l.Seq, l.DcRate, l.SoAmt, l.QuotationLineId)).Should().Equal((1, -10m, 900m, (long?)null), (2, -20m, 80m, 7L));
        (totals.SupplyAmt, totals.TaxAmt, totals.TotSoAmt).Should().Be((980m, 98m, 1078m));
        var zeroQty = () => SalesOrderEntryRules.CalculateLines(
            "USD", 1m, [new(null, 1, null, 0m, 100m, null, 10)], masters, new SalesOrderSettings("USD", TaxCalcMode.Document), rounder, decimals);
        zeroQty.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-001");
    }

    [Fact, Trait("Id", "SD-UT-652"), Trait("Rule", "SD-BR-652")]
    public void Number_IsQtYymmAndSixDigits_RestartingEveryMonth()
    {
        DocumentNumberFormat.Quotation.Next(new DateOnly(2026, 11, 5), null).Should().Be("QT2611000001");
        DocumentNumberFormat.Quotation.Next(new DateOnly(2026, 11, 5), "QT2611000041").Should().Be("QT2611000042");
        DocumentNumberFormat.Quotation.Next(new DateOnly(2026, 12, 1), "QT2611000041").Should().Be("QT2612000001");
    }

    [Fact, Trait("Id", "SD-UT-653"), Trait("Rule", "SD-BR-653")]
    public void ValidTo_DefaultsTo30Days_AndIsNotBeforeTheQuotationDate()
    {
        var dt = new DateOnly(2026, 11, 5);

        QuotationRules.DefaultValidTo(dt).Should().Be(new DateOnly(2026, 12, 5));
        QuotationRules.EnsureValidTo(dt, dt);
        var act = () => QuotationRules.EnsureValidTo(dt, dt.AddDays(-1));
        var error = act.Should().Throw<DomainException>().Which;
        (error.Code, error.Args[0], error.Args[1]).Should().Be(("SD-E-653", (object)"2026-11-04", (object)"2026-11-05"));
    }

    [Theory, Trait("Id", "SD-UT-654"), Trait("Rule", "SD-BR-654")]
    [InlineData("OP", 10, 10, "2026-11-20", "CV")]
    [InlineData("OP", 10, 4, "2026-11-20", "OP")]
    [InlineData("OP", 10, 4, "2026-11-19", "EX")]
    [InlineData("OP", 10, 10, "2026-11-19", "CV")]
    [InlineData("LO", 10, 4, "2026-11-19", "LO")]
    public void VisibleStatus_ConvertedThenExpiredThenStored(string stored, int qty, int converted, string validTo, string expected)
    {
        QuotationRules.VisibleStatus(stored, [new(qty, converted), new(5m, 5m)], DateOnly.Parse(validTo, System.Globalization.CultureInfo.InvariantCulture), Today).Should().Be(expected);
    }

    [Fact, Trait("Id", "SD-UT-654"), Trait("Rule", "SD-BR-654")]
    public void VisibleStatus_WithoutLines_IsNotConverted()
    {
        QuotationRules.VisibleStatus("OP", [], Today, Today).Should().Be("OP");
    }

    [Fact, Trait("Id", "SD-UT-655"), Trait("Rule", "SD-BR-655")]
    public void Lost_FromOpenOrExpiredWithAReason_ReopenOnlyFromLost()
    {
        QuotationRules.EnsureCanMarkLost("OP", "Price", "QT1");
        QuotationRules.EnsureCanMarkLost("EX", "Price", "QT1");
        QuotationRules.EnsureCanReopen("LO", "LO", "QT1");

        var converted = () => QuotationRules.EnsureCanMarkLost("CV", "Price", "QT1");
        var lost = () => QuotationRules.EnsureCanMarkLost("LO", "Price", "QT1");
        var noReason = () => QuotationRules.EnsureCanMarkLost("OP", " ", "QT1");
        var reopenOpen = () => QuotationRules.EnsureCanReopen("OP", "OP", "QT1");

        converted.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-655");
        lost.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-655");
        noReason.Should().Throw<DomainException>().Which.Code.Should().Be("Common-E-005");
        reopenOpen.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-655");
    }

    [Fact, Trait("Id", "SD-UT-656"), Trait("Rule", "SD-BR-656")]
    public void ConvertedLines_StayWithTheirItemAndQty_AndLockCustomerAndCurrency()
    {
        QuotationStoredLine[] stored = [new(1, 100, 10m, 4m), new(2, 200, 5m, 0m)];

        // Unconverted line removed, converted line kept at its converted quantity: allowed
        QuotationRules.EnsureLineChanges(stored, [new(1, 100, 4m)], customerOrCurrencyChanged: false, "QT1");
        // Nothing converted: customer and currency may change
        QuotationRules.EnsureLineChanges([new(2, 200, 5m, 0m)], [], customerOrCurrencyChanged: true, "QT1");

        Action[] blocked =
        [
            () => QuotationRules.EnsureLineChanges(stored, [new(2, 200, 5m)], false, "QT1"),
            () => QuotationRules.EnsureLineChanges(stored, [new(1, 100, 3m)], false, "QT1"),
            () => QuotationRules.EnsureLineChanges(stored, [new(1, 101, 10m)], false, "QT1"),
            () => QuotationRules.EnsureLineChanges(stored, [new(1, 100, 10m)], true, "QT1"),
            () => QuotationRules.EnsureEditable("CV", "QT1"),
            () => QuotationRules.EnsureEditable("LO", "QT1"),
            () => QuotationRules.EnsureDeletable("OP", stored, "QT1"),
        ];
        foreach (var act in blocked)
        {
            act.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-656");
        }
        QuotationRules.EnsureEditable("EX", "QT1");
        QuotationRules.EnsureDeletable("EX", [new(2, 200, 5m, 0m)], "QT1");
    }

    [Fact, Trait("Id", "SD-UT-657"), Trait("Rule", "SD-BR-657")]
    public void Take_NeedsAnOpenQuotationOfTheCustomerAndCurrency_WithinTheRemainingQty()
    {
        var sources = Sources(Source());

        QuotationConversion.EnsureTakes([new(7, [100], 0m, 6m)], sources, 1, "USD", Today);

        Action[] blocked =
        [
            () => QuotationConversion.EnsureTakes([new(7, [100], 0m, 7m)], sources, 1, "USD", Today),
            () => QuotationConversion.EnsureTakes([new(7, [100], 0m, 1m)], sources, 2, "USD", Today),
            () => QuotationConversion.EnsureTakes([new(7, [100], 0m, 1m)], sources, 1, "KRW", Today),
            () => QuotationConversion.EnsureTakes([new(7, [101], 0m, 1m)], sources, 1, "USD", Today),
            () => QuotationConversion.EnsureTakes([new(7, [100], 0m, 1m)], Sources(Source() with { Status = "LO" }), 1, "USD", Today),
            () => QuotationConversion.EnsureTakes([new(7, [100], 0m, 1m)], Sources(Source() with { ValidTo = Today.AddDays(-1) }), 1, "USD", Today),
            () => QuotationConversion.EnsureTakes([new(8, [100], 0m, 1m)], sources, 1, "USD", Today),
        ];
        foreach (var act in blocked)
        {
            act.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-657");
        }
        QuotationConversion.RemainingQty(10m, 4m).Should().Be(6m);
        QuotationConversion.RemainingQty(10m, 12m).Should().Be(0m);
    }

    [Fact, Trait("Id", "SD-UT-658"), Trait("Rule", "SD-BR-658")]
    public void Take_CountsTheOrdersOwnQuantityAsItsOwn_AndShrinkingIsAllowedOnAnExpiredQuotation()
    {
        // 10 quoted, 4 converted of which 3 by this order: it may grow to 9 but not to 10
        var sources = Sources(Source());
        QuotationConversion.EnsureTakes([new(7, [100], 3m, 9m)], sources, 1, "USD", Today);
        var tooMuch = () => QuotationConversion.EnsureTakes([new(7, [100], 3m, 10m)], sources, 1, "USD", Today);
        tooMuch.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-657");

        var expired = Sources(Source() with { ValidTo = Today.AddDays(-1) });
        QuotationConversion.EnsureTakes([new(7, [100], 3m, 2m), new(7, [], 3m, 0m)], expired, 1, "USD", Today);
        var grow = () => QuotationConversion.EnsureTakes([new(7, [100], 3m, 4m)], expired, 1, "USD", Today);
        grow.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-657");
    }

    private static QuotationSourceLine Source() =>
        new(7, 70, "QT2611000001", 1, "USD", "OP", Today, 1, 100, 10m, 50m, "A", -10m, 10, 4m);

    private static Dictionary<long, QuotationSourceLine> Sources(params QuotationSourceLine[] lines) => lines.ToDictionary(l => l.Id);
}
