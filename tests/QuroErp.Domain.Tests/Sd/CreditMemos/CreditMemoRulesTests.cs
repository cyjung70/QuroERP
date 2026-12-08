using System.Globalization;
using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.CreditMemos;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Domain.Sd.Shipments;

namespace QuroErp.Domain.Tests.Sd.CreditMemos;

/// <summary>Credit Memo checks before save (SD-UC-004, docs/business-rules/SD/credit-memo.md).</summary>
public class CreditMemoRulesTests
{
    private const long Stock = 1;
    private const long Service = 2;
    private const long Kit = 3;
    private const long Vat10 = 10;
    private const long NoTax = 11;

    private static readonly CreditMemoMasters Masters = new(
        new Dictionary<long, string> { [Stock] = "INVENTORY", [Service] = "SERVICE", [Kit] = "KIT" },
        new Dictionary<long, string> { [Stock] = "BOLT", [Service] = "FREIGHT", [Kit] = "KIT-1" },
        new HashSet<long> { Vat10, NoTax },
        new Dictionary<long, long> { [Stock] = Vat10, [Service] = NoTax, [Kit] = Vat10 });

    [Theory, Trait("Id", "SD-UT-201")]
    [InlineData(0)]
    [InlineData(-1)]
    public void Line_QtyNotAboveZero_IsRefused(decimal qty)
    {
        var act = () => CreditMemoRules.Line(new(null, Stock, null, qty, 10m, null), 2, Masters);

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(e => e.Code == CreditMemoRules.QtyCode && (int)e.Args[0] == 2);
    }

    [Fact, Trait("Id", "SD-UT-201"), Trait("Id", "SD-UT-209")]
    public void StoredValues_AreNegative_AndShownPositive_WithTheBalanceEqualToTheTotal()
    {
        var totals = CreditMemoRules.Stored(new ShipmentInvoiceTotals(100m, 10m, 110m, 110m));
        var line = CreditMemoRules.Stored(new ShipmentInvoiceLineAmounts(1, 100m, 100m, 10m));

        totals.Should().Be(new ShipmentInvoiceTotals(-100m, -10m, -110m, -110m));
        line.Should().Be(new ShipmentInvoiceLineAmounts(1, -100m, -100m, -10m));
        CreditMemoRules.Flip(totals.TotDnAmt).Should().Be(110m);
        CreditMemoRules.Flip(0m).Should().Be(0m);
    }

    [Fact, Trait("Id", "SD-UT-202")]
    public void Line_PriceZero_IsRefused_ANegativePriceIsKept()
    {
        var zero = () => CreditMemoRules.Line(new(null, Stock, null, 1m, 0m, null), 1, Masters);

        zero.Should().Throw<DomainException>().Which.Code.Should().Be(CreditMemoRules.PriceCode);
        CreditMemoRules.Line(new(null, Stock, null, 1m, -5m, null), 1, Masters).DnPrc.Should().Be(-5m);
    }

    [Theory, Trait("Id", "SD-UT-203"), Trait("Id", "SD-UT-211")]
    [InlineData("OP", -100, -100, false, true)]
    [InlineData(null, -100, -100, false, true)]
    [InlineData("OP", -100, -40, false, false)]
    [InlineData("PA", -100, 0, false, false)]
    [InlineData("OP", -100, -100, true, false)]
    // A void Credit Memo has total = balance = 0, so only its status keeps it closed
    [InlineData("VO", 0, 0, false, false)]
    public void EnsureEditable_OnlyBeforeItIsApplied_AndNeverWhenADocumentMadeItOrItIsVoid(
        string? status, decimal total, decimal balance, bool madeByDocument, bool editable)
    {
        var act = () => CreditMemoRules.EnsureEditable("CM2611000001", status, total, balance, madeByDocument);

        if (editable)
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<DomainException>()
                .Which.Should().Match<DomainException>(e => e.Code == CreditMemoRules.LockedCode && (string)e.Args[0] == "CM2611000001");
        }
    }

    [Theory, Trait("Id", "SD-UT-204")]
    [InlineData("OP", -100, -100, "OP")]
    [InlineData("OP", -100, -40, "PA")]
    [InlineData("OP", -100, 0, "CL")]
    [InlineData("VO", 0, 0, "VO")]
    [InlineData(null, -100, -100, "OP")]
    public void Status_FollowsTheInvoiceFormula(string? stored, decimal total, decimal balance, string expected) =>
        CreditMemoRules.Status(stored, total, balance).Should().Be(expected);

    [Fact, Trait("Id", "SD-UT-205"), Trait("Id", "SD-UT-210")]
    public void ACreditMemo_TakesNoStockBack() => CreditMemoRules.Restock.Should().BeFalse();

    [Fact, Trait("Id", "SD-UT-207")]
    public void Line_TakesInventoryAndServiceItems_WithTheDefaultTaxCode_ButNotAKitOrAnUnknownItem()
    {
        var kit = () => CreditMemoRules.Line(new(null, Kit, null, 1m, 10m, null), 3, Masters);
        var unknown = () => CreditMemoRules.Line(new(null, 99, null, 1m, 10m, null), 4, Masters);

        CreditMemoRules.Line(new(null, Stock, "Bolt", 2m, 10m, null), 1, Masters)
            .Should().Be(new CreditMemoLine(null, 1, Stock, "Bolt", 2m, 10m, Vat10));
        CreditMemoRules.Line(new(7, Service, null, 1m, 30m, Vat10), 2, Masters)
            .Should().Be(new CreditMemoLine(7, 2, Service, null, 1m, 30m, Vat10));
        kit.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.ItemTypeCode && (int)e.Args[0] == 3 && (string)e.Args[1] == "KIT-1");
        unknown.Should().Throw<DomainException>().Which.Code.Should().Be(SalesOrderEntryRules.ItemCode);
    }

    [Fact]
    public void Line_TaxCodeNotInUse_IsRequired()
    {
        var act = () => CreditMemoRules.Line(new(null, Stock, null, 1m, 10m, 77), 1, Masters);

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.RequiredCode && (string)e.Args[0] == "taxCodeId");
    }

    [Fact, Trait("Id", "SD-UT-208")]
    public void Reasons_AreEight_EachFalseUnlessChecked()
    {
        CreditMemoRules.Reasons(null).Should().Equal(false, false, false, false, false, false, false, false);
        CreditMemoRules.Reasons([false, true]).Should().Equal(false, true, false, false, false, false, false, false);
        CreditMemoRules.Reasons([true, true, true, true, true, true, true, true, true]).Should().HaveCount(8).And.OnlyContain(r => r);
    }

    [Fact, Trait("Id", "SD-UT-212")]
    public void EnsureSameCustomer_RefusesAnotherCustomer()
    {
        var act = () => CreditMemoRules.EnsureSameCustomer(5, 6);

        act.Should().Throw<DomainException>().Which.Code.Should().Be(CreditMemoRules.CustomerLockedCode);
        CreditMemoRules.EnsureSameCustomer(5, 5);
    }

    [Theory, Trait("Id", "SD-UT-213"), Trait("Rule", "SD-BR-213")]
    [InlineData("2026-11-01", true)]
    [InlineData("2026-11-30", true)]
    [InlineData("2026-12-01", false)]
    [InlineData("2026-10-31", false)]
    [InlineData("2025-11-15", false)]
    public void EnsureSameMonth_AllowsADateInTheSameMonthOnly(string requested, bool allowed)
    {
        var date = DateOnly.Parse(requested, CultureInfo.InvariantCulture);

        var act = () => CreditMemoRules.EnsureSameMonth("CM2611000001", new DateOnly(2026, 11, 15), date);

        if (allowed)
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
                e => e.Code == CreditMemoRules.MonthLockedCode && (string)e.Args[0] == "CM2611000001");
        }
    }

    [Fact, Trait("Id", "SD-UT-214"), Trait("Rule", "SD-BR-214")]
    public void EnsureNotRestocked_RefusesAMigratedCreditMemoThatTookStockBack()
    {
        var act = () => CreditMemoRules.EnsureNotRestocked("CM2001000001", restocked: true);

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.RestockedCode && (string)e.Args[0] == "CM2001000001");
        CreditMemoRules.EnsureNotRestocked("CM2611000001", restocked: false);
    }

    [Theory, Trait("Id", "SD-UT-215"), Trait("Rule", "SD-BR-215")]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, false)]
    [InlineData(2, 5, false)]
    [InlineData(1, -0.01, true)]
    [InlineData(2, -50, true)]
    public void EnsureTotal_NeedsALine_AndAStoredTotalBelowZero(int lineCount, decimal storedTotal, bool allowed)
    {
        var act = () => CreditMemoRules.EnsureTotal(lineCount, storedTotal);

        if (allowed)
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<DomainException>().Which.Code.Should().Be(CreditMemoRules.TotalCode);
        }
    }

    [Fact, Trait("Id", "SD-UT-231")]
    public void EnsureCurrency_RefusesAnotherCurrencyThanTheOriginalInvoices_AndNeedsNoneWithoutOne()
    {
        var act = () => CreditMemoRules.EnsureCurrency("KRW", "USD");

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.CurrencyCode && (string)e.Args[0] == "KRW" && (string)e.Args[1] == "USD");
        CreditMemoRules.EnsureCurrency("USD", "USD");
        CreditMemoRules.EnsureCurrency("KRW", null);
    }
}
