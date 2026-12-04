using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.ApPayments;
using QuroErp.Domain.Mm.SupplierInvoices;

namespace QuroErp.Domain.Tests.Mm.ApPayments;

/// <summary>AP payment rules (MM-UC-020, docs/business-rules/MM/ap-payment.md), one test or more per rule.</summary>
public class ApPaymentRulesTests
{
    private const long Vendor = 7;
    private static readonly DateOnly Day = new(2026, 12, 4);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("EUR", 2), new Currency("KRW", 0)]);
    private static readonly ApPaymentHeader Header = new(Vendor, Day, "WIRE_TRANSFER", "USD", 1m, null, 100m, null);

    [Fact, Trait("Id", "MM-UT-951"), Trait("Rule", "MM-BR-951")]
    public void Numbers_AreCpYymmAndSixDigits_FromOneEachMonth()
    {
        ApPaymentRules.NumberFormat.Next(Day, null).Should().Be("CP2612000001");
        ApPaymentRules.NumberFormat.Next(Day, "CP2612000041").Should().Be("CP2612000042");
        // A migrated 5-digit number of the month is continued after (SD-BR-006)
        ApPaymentRules.NumberFormat.Next(Day, "CP261200007").Should().Be("CP2612000008");
    }

    [Theory, Trait("Id", "MM-UT-952"), Trait("Rule", "MM-BR-952")]
    [InlineData(0L, "WIRE_TRANSFER", true, "vendorId")]
    [InlineData(Vendor, null, false, "payMethod")]
    [InlineData(Vendor, "BARTER", false, "payMethod")]
    public void VendorAndAnInUsePaymentMethod_AreRequired(long vendor, string? method, bool inUse, string field)
    {
        var check = () => ApPaymentRules.CheckHeader(Header with { VendorId = vendor, PayMethod = method }, inUse, "USD");

        check.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == ApPaymentRules.RequiredCode && (string)e.Args[0] == field);
    }

    [Fact, Trait("Id", "MM-UT-952"), Trait("Rule", "MM-BR-952")]
    public void APaymentDate_IsRequired_AndAGoodHeaderPasses()
    {
        var noDate = () => ApPaymentRules.CheckHeader(Header with { ClsDt = default }, true, "USD");

        noDate.Should().Throw<DomainException>().Which.Args.Should().Equal("clsDt");
        ApPaymentRules.CheckHeader(Header, true, "USD");
    }

    [Theory, Trait("Id", "MM-UT-964"), Trait("Rule", "BC-BR-412")]
    [InlineData("USD", 1.1)]
    [InlineData("EUR", 0)]
    public void TheRate_IsAbove0_And1ForTheBaseCurrency(string currency, decimal rate)
    {
        var check = () => ApPaymentRules.CheckHeader(Header with { CurrencyCode = currency, ExchangeRate = rate }, true, "USD");

        check.Should().Throw<DomainException>().Which.Code.Should().Be(ExchangeRateRules.InvalidCode);
    }

    [Fact, Trait("Id", "MM-UT-953"), Trait("Rule", "MM-BR-953")]
    public void AnInvoiceOfAnotherVendor_VoidOrWithoutBalance_OrTwice_IsRefused()
    {
        var other = Invoice(1, 100m) with { VendorId = 99 };
        var voided = Invoice(2, 100m) with { Status = SupplierInvoiceStatus.Void };
        var paid = Invoice(3, 100m) with { ClsAmt = 100m, BalAmt = 0m, Status = SupplierInvoiceStatus.Closed };
        var open = Invoice(4, 50m);

        foreach (var invoice in new[] { other, voided, paid })
        {
            Code(() => Calculate([New(invoice.Id, 10m)], invoice)).Should().Be(ApPaymentRules.InvoiceCode);
        }
        Code(() => Calculate([New(4, 10m), New(4, 20m)], open)).Should().Be(ApPaymentRules.InvoiceCode);
    }

    [Fact, Trait("Id", "MM-UT-953")]
    public void AnInvoiceNotInTheCompany_IsNotFound()
    {
        Code(() => Calculate([New(5, 10m)])).Should().Be(ApPaymentRules.NotFoundCode);
    }

    [Theory, Trait("Id", "MM-UT-954"), Trait("Rule", "MM-BR-954")]
    [InlineData(100, 0)]
    [InlineData(100, -10)]
    [InlineData(-30, 10)]
    public void AnAmount_IsNot0_AndHasTheBalancesSign(decimal balance, decimal amount)
    {
        var invoice = Invoice(1, balance);

        Code(() => Calculate([New(1, amount)], invoice)).Should().Be(ApPaymentRules.AmountCode);
    }

    [Fact, Trait("Id", "MM-UT-954"), Trait("Rule", "MM-BR-954"), Trait("Rule", "MM-BR-957")]
    public void ADebitMemo_OffsetsAnInvoiceOfTheSamePayment()
    {
        var invoice = Invoice(1, 100m);
        var memo = Invoice(2, -30m) with { Type = SupplierInvoiceType.DebitMemo };

        var result = Calculate([New(1, 100m), New(2, -30m)], invoice, memo);

        result.TotalAmt.Should().Be(70m);
        result.Invoices.Should().Equal(
            new InvoicePayment(1, 100m, 0m, SupplierInvoiceStatus.Closed), new InvoicePayment(2, -30m, 0m, SupplierInvoiceStatus.Closed));
    }

    [Theory, Trait("Id", "MM-UT-955"), Trait("Rule", "MM-BR-955")]
    [InlineData(100, 100.01)]
    [InlineData(-30, -31)]
    public void AnAmountPastTheBalance_IsRefused(decimal balance, decimal amount)
    {
        var invoice = Invoice(1, balance);

        var error = Throws(() => Calculate([New(1, amount)], invoice, header: Header with { PayAmt = 1000m }));

        (error.Code, error.Args[1]).Should().Be((ApPaymentRules.BalanceCode, balance));
    }

    [Fact, Trait("Id", "MM-UT-955"), Trait("Rule", "MM-BR-761")]
    public void PartOfTheBalance_LeavesTheInvoicePartlyPaid()
    {
        var invoice = Invoice(1, 100m) with { ClsAmt = 20m, BalAmt = 80m, Status = SupplierInvoiceStatus.PartiallyPaid };

        var result = Calculate([New(1, 30m)], invoice);

        result.Invoices.Should().Equal(new InvoicePayment(1, 50m, 50m, SupplierInvoiceStatus.PartiallyPaid));
    }

    [Fact, Trait("Id", "MM-UT-956"), Trait("Rule", "MM-BR-956")]
    public void ASavedLine_ComesBackUnchanged_OrIsRefused()
    {
        var invoice = Invoice(1, 100m) with { ClsAmt = 40m, BalAmt = 60m };
        StoredApClear[] stored = [new(11, 1, 1, 40m)];

        var changed = () => ApPaymentRules.Calculate(Header, stored, [new ApClearInput(11, 1, 50m)], Map(invoice), "USD", Rounder);
        var foreign = () => ApPaymentRules.Calculate(Header, stored, [new ApClearInput(12, 1, 40m)], Map(invoice), "USD", Rounder);
        var kept = ApPaymentRules.Calculate(Header, stored, [new ApClearInput(11, 1, 40m)], Map(invoice), "USD", Rounder);

        Code(changed).Should().Be(ApPaymentRules.SavedLineCode);
        Code(foreign).Should().Be(ApPaymentRules.SavedLineCode);
        (kept.Lines.Single().Id, kept.TotalAmt, kept.Invoices.Count).Should().Be((11L, 40m, 0));
    }

    [Fact, Trait("Id", "MM-UT-957"), Trait("Rule", "MM-BR-957")]
    public void OnlyDebitMemos_GiveANegativeTotal_AndAreRefused()
    {
        var memo = Invoice(2, -30m) with { Type = SupplierInvoiceType.DebitMemo };

        Code(() => Calculate([New(2, -30m)], memo)).Should().Be(ApPaymentRules.TotalCode);
    }

    [Fact, Trait("Id", "MM-UT-957"), Trait("Rule", "MM-BR-957")]
    public void AnInvoiceAndAnEqualDebitMemo_SaveWithAPaymentAmountOf0()
    {
        var invoice = Invoice(1, 30m);
        var memo = Invoice(2, -30m) with { Type = SupplierInvoiceType.DebitMemo };

        var result = Calculate([New(1, 30m), New(2, -30m)], invoice, memo, header: Header with { PayAmt = 0m });

        result.TotalAmt.Should().Be(0m);
    }

    [Theory, Trait("Id", "MM-UT-958"), Trait("Rule", "MM-BR-958")]
    [InlineData(-1, 0)]
    [InlineData(50, 60)]
    public void ThePaymentAmount_IsNotBelow0OrTheTotal(decimal payAmt, decimal total)
    {
        var check = () => ApPaymentRules.EnsureTotals(payAmt, total);

        Code(check).Should().Be(ApPaymentRules.PayAmtCode);
        ApPaymentRules.EnsureTotals(60m, 60m);
        ApPaymentRules.EnsureTotals(100m, 60m);
    }

    [Fact, Trait("Id", "MM-UT-959"), Trait("Rule", "MM-BR-959"), Trait("Rule", "MM-BR-955")]
    public void DeletingLines_GivesTheirAmountBack()
    {
        var invoice = Invoice(1, 100m) with { ClsAmt = 100m, BalAmt = 0m, Status = SupplierInvoiceStatus.Closed };
        var memo = Invoice(2, -30m) with { Type = SupplierInvoiceType.DebitMemo, ClsAmt = -30m, BalAmt = 0m, Status = SupplierInvoiceStatus.Closed };
        StoredApClear[] stored = [new(11, 1, 1, 100m), new(12, 2, 2, -30m)];

        var reversed = ApPaymentRules.Reverse(stored, Map(invoice, memo));
        var oneLeft = ApPaymentRules.Calculate(Header, stored, [new ApClearInput(11, 1, 100m)], Map(invoice, memo), "USD", Rounder);

        reversed.Should().Equal(
            new InvoicePayment(1, 0m, 100m, SupplierInvoiceStatus.Open), new InvoicePayment(2, 0m, -30m, SupplierInvoiceStatus.Open));
        (oneLeft.TotalAmt, oneLeft.Invoices.Single()).Should().Be((100m, new InvoicePayment(2, 0m, -30m, SupplierInvoiceStatus.Open)));
    }

    [Fact, Trait("Id", "MM-UT-959"), Trait("Rule", "MM-BR-955")]
    public void ADeletedLine_MayComeBackWithAnotherAmount()
    {
        var invoice = Invoice(1, 100m) with { ClsAmt = 100m, BalAmt = 0m, Status = SupplierInvoiceStatus.Closed };

        var result = ApPaymentRules.Calculate(Header, [new(11, 1, 1, 100m)], [New(1, 40m)], Map(invoice), "USD", Rounder);

        result.Lines.Should().Equal(new ApClear(null, 2, 1, 40m, 0m));
        result.Invoices.Should().Equal(new InvoicePayment(1, 40m, 60m, SupplierInvoiceStatus.PartiallyPaid));
    }

    [Fact, Trait("Id", "MM-UT-963"), Trait("Rule", "MM-BR-963")]
    public void NewLines_TakeTheNextSeqAfterEverySavedLine()
    {
        var a = Invoice(1, 100m) with { ClsAmt = 10m, BalAmt = 90m };
        var b = Invoice(2, 100m);
        var c = Invoice(3, 100m) with { ClsAmt = 5m, BalAmt = 95m };
        StoredApClear[] stored = [new(11, 1, 1, 10m), new(12, 4, 3, 5m)];

        var result = ApPaymentRules.Calculate(Header, stored, [new ApClearInput(11, 1, 10m), New(2, 20m)], Map(a, b, c), "USD", Rounder);

        result.Lines.Select(l => (l.Id, l.Seq)).Should().Equal((11L, 1), ((long?)null, 5));
    }

    [Fact, Trait("Id", "MM-UT-960"), Trait("Rule", "MM-BR-960"), Trait("Rule", "MM-BR-957")]
    public void TheTotal_IsTheSumOfTheLines()
    {
        var a = Invoice(1, 100m);
        var b = Invoice(2, 50m);

        Calculate([New(1, 60m), New(2, 25.5m)], a, b).TotalAmt.Should().Be(85.5m);
    }

    [Fact, Trait("Id", "MM-UT-964"), Trait("Rule", "MM-BR-964")]
    public void AnInvoiceInAnotherCurrency_IsRefused()
    {
        var invoice = Invoice(1, 100m) with { CurrencyCode = "EUR" };

        Throws(() => Calculate([New(1, 10m)], invoice)).Args.Should().Equal("VI1", "USD");
    }

    [Fact, Trait("Id", "MM-UT-964"), Trait("Rule", "MM-BR-964"), Trait("Id", "MM-UT-966"), Trait("Rule", "MM-BR-966")]
    public void ASavedPayment_KeepsItsVendor_AndItsCurrencyWhileItHasLines()
    {
        var vendor = () => ApPaymentRules.EnsureHeaderChange("CP2612000001", 8, "USD", false, Header);
        var currency = () => ApPaymentRules.EnsureHeaderChange("CP2612000001", Vendor, "EUR", true, Header);

        Code(vendor).Should().Be(ApPaymentRules.VendorLockedCode);
        Code(currency).Should().Be(ApPaymentRules.CurrencyMismatchCode);
        ApPaymentRules.EnsureHeaderChange("CP2612000001", Vendor, "EUR", false, Header);
    }

    [Fact, Trait("Id", "MM-UT-965"), Trait("Rule", "MM-BR-965"), Trait("Rule", "BC-BR-414")]
    public void EachLine_KeepsItsExchangeDifferenceInBaseCurrency()
    {
        var header = Header with { CurrencyCode = "EUR", ExchangeRate = 1.12m };
        var invoice = Invoice(1, 100m) with { CurrencyCode = "EUR", ExchangeRate = 1.1m };

        var result = Calculate([New(1, 33.33m)], invoice, header: header);

        // 33.33 × 1.12 = 37.33, 33.33 × 1.1 = 36.66
        result.Lines.Single().FxDiffBaseAmt.Should().Be(0.67m);
    }

    [Fact, Trait("Id", "MM-UT-962"), Trait("Rule", "MM-BR-962"), Trait("Rule", "MM-BR-761")]
    public void TheInvoiceStatus_FollowsItsBalance()
    {
        var invoice = Invoice(1, 100m);

        Calculate([New(1, 100m)], invoice).Invoices.Single().Status.Should().Be(SupplierInvoiceStatus.Closed);
        Calculate([New(1, 1m)], invoice).Invoices.Single().Status.Should().Be(SupplierInvoiceStatus.PartiallyPaid);
    }

    private static PaymentInvoice Invoice(long id, decimal balance) =>
        new(id, $"VI{id}", SupplierInvoiceType.Invoice, SupplierInvoiceStatus.Open, Vendor, "USD", 1m, balance, 0m, balance);

    private static ApClearInput New(long invoiceId, decimal amount) => new(null, invoiceId, amount);

    private static Dictionary<long, PaymentInvoice> Map(params PaymentInvoice[] invoices) => invoices.ToDictionary(i => i.Id);

    private static ApPaymentCalculation Calculate(ApClearInput[] lines, params PaymentInvoice[] invoices) =>
        Calculate(lines, invoices, Header with { PayAmt = 1000m });

    private static ApPaymentCalculation Calculate(ApClearInput[] lines, PaymentInvoice invoice, ApPaymentHeader header) =>
        Calculate(lines, [invoice], header);

    private static ApPaymentCalculation Calculate(ApClearInput[] lines, PaymentInvoice a, PaymentInvoice b, ApPaymentHeader header) =>
        Calculate(lines, [a, b], header);

    private static ApPaymentCalculation Calculate(ApClearInput[] lines, PaymentInvoice[] invoices, ApPaymentHeader header) =>
        ApPaymentRules.Calculate(header, [], lines, Map(invoices), "USD", Rounder);

    private static DomainException Throws(Action action) => action.Should().Throw<DomainException>().Which;

    private static DomainException Throws(Func<object> action) => action.Should().Throw<DomainException>().Which;

    private static string Code(Action action) => Throws(action).Code;

    private static string Code(Func<object> action) => Throws(action).Code;
}
