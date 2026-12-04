using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.ArReceipts;
using QuroErp.Domain.Sd.SalesInvoices;

namespace QuroErp.Domain.Tests.Sd.ArReceipts;

/// <summary>AR receipt rules (SD-UC-029, docs/business-rules/SD/ar-receipt.md), one test or more per rule.</summary>
public class ArReceiptRulesTests
{
    private const long Customer = 7;
    private static readonly DateOnly Day = new(2026, 12, 4);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("EUR", 2), new Currency("KRW", 0)]);
    private static readonly ArReceiptHeader Header = new(Customer, Day, "CHECK", "USD", 1m, null, 1000m, null);

    [Fact, Trait("Id", "SD-UT-701"), Trait("Rule", "SD-BR-701")]
    public void Numbers_AreCrYymmAndSixDigits_FromOneEachMonth()
    {
        ArReceiptRules.NumberFormat.Next(Day, null).Should().Be("CR2612000001");
        ArReceiptRules.NumberFormat.Next(Day, "CR2612000041").Should().Be("CR2612000042");
        // A migrated 5-digit number of the month is continued after (SD-BR-006)
        ArReceiptRules.NumberFormat.Next(Day, "CR261200007").Should().Be("CR2612000008");
    }

    [Theory, Trait("Id", "SD-UT-702"), Trait("Rule", "SD-BR-702")]
    [InlineData(0L, "CHECK", true, "customerId")]
    [InlineData(Customer, null, false, "payMethod")]
    [InlineData(Customer, "BARTER", false, "payMethod")]
    public void CustomerAndAnInUsePaymentMethod_AreRequired(long customer, string? method, bool inUse, string field)
    {
        var check = () => ArReceiptRules.CheckHeader(Header with { CustomerId = customer, PayMethod = method }, inUse, "USD");

        check.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == ArReceiptRules.RequiredCode && (string)e.Args[0] == field);
    }

    [Fact, Trait("Id", "SD-UT-702"), Trait("Rule", "SD-BR-702")]
    public void AReceiptDate_IsRequired_AndAGoodHeaderPasses()
    {
        var noDate = () => ArReceiptRules.CheckHeader(Header with { ClsDt = default }, true, "USD");

        noDate.Should().Throw<DomainException>().Which.Args.Should().Equal("clsDt");
        ArReceiptRules.CheckHeader(Header, true, "USD");
    }

    [Theory, Trait("Id", "SD-UT-721"), Trait("Rule", "BC-BR-412")]
    [InlineData("USD", 1.1)]
    [InlineData("EUR", 0)]
    public void TheRate_IsAbove0_And1ForTheBaseCurrency(string currency, decimal rate)
    {
        var check = () => ArReceiptRules.CheckHeader(Header with { CurrencyCode = currency, ExchangeRate = rate }, true, "USD");

        check.Should().Throw<DomainException>().Which.Code.Should().Be(ExchangeRateRules.InvalidCode);
    }

    [Fact, Trait("Id", "SD-UT-703"), Trait("Rule", "SD-BR-703")]
    public void AnInvoiceOfAnotherCustomer_VoidACreditMemoOrWithoutBalance_OrTwice_IsRefused()
    {
        var other = Invoice(1, 100m) with { CustomerId = 99 };
        var voided = Invoice(2, 100m) with { Status = SalesInvoiceStatus.Void };
        var memo = Invoice(3, 100m) with { Type = SalesInvoiceTypes.CreditMemo };
        var paid = Invoice(4, 100m) with { BalAmt = 0m, Status = SalesInvoiceStatus.Closed };
        var open = Invoice(5, 50m);

        foreach (var invoice in new[] { other, voided, memo, paid })
        {
            Code(() => Calculate([New(invoice.Id, 10m)], invoice)).Should().Be(ArReceiptRules.InvoiceCode);
        }
        Code(() => Calculate([New(5, 10m), New(5, 20m)], open)).Should().Be(ArReceiptRules.InvoiceCode);
    }

    [Fact, Trait("Id", "SD-UT-703")]
    public void AnInvoiceNotInTheCompany_IsNotFound()
    {
        Code(() => Calculate([New(5, 10m)])).Should().Be(ArReceiptRules.NotFoundCode);
    }

    [Theory, Trait("Id", "SD-UT-704"), Trait("Rule", "SD-BR-704")]
    [InlineData(-1, 0)]
    [InlineData(10, -1)]
    [InlineData(0, 0)]
    public void AmountAndDiscount_AreNotBelow0_AndAbove0Together(decimal amount, decimal discount)
    {
        var invoice = Invoice(1, 100m);

        Throws(() => Calculate([New(1, amount, discount)], invoice)).Should().Match<DomainException>(
            e => e.Code == ArReceiptRules.AmountCode && (decimal)e.Args[1] == amount && (decimal)e.Args[2] == discount);
    }

    [Fact, Trait("Id", "SD-UT-704"), Trait("Rule", "SD-BR-704")]
    public void ADiscountAlone_ClearsTheInvoice()
    {
        var invoice = Invoice(1, 5m);

        var result = Calculate([New(1, 0m, 5m)], invoice);

        (result.TotalAmt, result.DcAmt).Should().Be((0m, 5m));
        result.Invoices.Should().Equal(new InvoiceReceipt(1, 0m, SalesInvoiceStatus.Closed));
    }

    [Theory, Trait("Id", "SD-UT-705"), Trait("Rule", "SD-BR-705")]
    [InlineData(100.01, 0)]
    [InlineData(95, 5.01)]
    public void AmountAndDiscountPastTheBalance_AreRefused(decimal amount, decimal discount)
    {
        var invoice = Invoice(1, 100m);

        var error = Throws(() => Calculate([New(1, amount, discount)], invoice));

        (error.Code, error.Args[1]).Should().Be((ArReceiptRules.BalanceCode, 100m));
    }

    [Fact, Trait("Id", "SD-UT-705"), Trait("Rule", "SD-BR-705"), Trait("Rule", "SD-BR-712")]
    public void AmountAndDiscount_ComeOffTheBalance_AndPartLeavesTheInvoicePartlyPaid()
    {
        var invoice = Invoice(1, 100m) with { BalAmt = 80m, Status = SalesInvoiceStatus.PartlyPaid };

        var result = Calculate([New(1, 30m, 2m)], invoice);

        result.Invoices.Should().Equal(new InvoiceReceipt(1, 48m, SalesInvoiceStatus.PartlyPaid));
    }

    [Fact, Trait("Id", "SD-UT-706"), Trait("Rule", "SD-BR-706")]
    public void ASavedLine_ComesBackUnchanged_OrIsRefused()
    {
        var invoice = Invoice(1, 100m) with { BalAmt = 58m };
        StoredArClear[] stored = [new(11, 1, 1, 40m, 2m)];

        var amount = () => ArReceiptRules.Calculate(Header, stored, [new ArClearInput(11, 1, 50m, 2m)], Map(invoice), "USD", Rounder);
        var discount = () => ArReceiptRules.Calculate(Header, stored, [new ArClearInput(11, 1, 40m, 0m)], Map(invoice), "USD", Rounder);
        var foreign = () => ArReceiptRules.Calculate(Header, stored, [new ArClearInput(12, 1, 40m, 2m)], Map(invoice), "USD", Rounder);
        var kept = ArReceiptRules.Calculate(Header, stored, [new ArClearInput(11, 1, 40m, 2m)], Map(invoice), "USD", Rounder);

        Code(amount).Should().Be(ArReceiptRules.SavedLineCode);
        Code(discount).Should().Be(ArReceiptRules.SavedLineCode);
        Code(foreign).Should().Be(ArReceiptRules.SavedLineCode);
        (kept.Lines.Single().Id, kept.TotalAmt, kept.DcAmt, kept.Invoices.Count).Should().Be((11L, 40m, 2m, 0));
    }

    [Fact, Trait("Id", "SD-UT-707"), Trait("Rule", "SD-BR-707")]
    public void TheTotals_AreTheSumsOfTheLines()
    {
        var a = Invoice(1, 100m);
        var b = Invoice(2, 50m);

        var result = Calculate([New(1, 60m, 1m), New(2, 25.5m, 0.5m)], a, b);

        (result.TotalAmt, result.DcAmt).Should().Be((85.5m, 1.5m));
    }

    [Theory, Trait("Id", "SD-UT-708"), Trait("Rule", "SD-BR-708")]
    [InlineData(-1, 0)]
    [InlineData(1000, 1100)]
    public void TheReceivedAmount_IsNotBelow0OrTheTotal(decimal receiveAmt, decimal total)
    {
        Code(() => ArReceiptRules.EnsureReceiveAmt(receiveAmt, total)).Should().Be(ArReceiptRules.ReceiveAmtCode);
        ArReceiptRules.EnsureReceiveAmt(900m, 900m);
        ArReceiptRules.EnsureReceiveAmt(1000m, 900m);
    }

    [Fact, Trait("Id", "SD-UT-708"), Trait("Rule", "SD-BR-708")]
    public void TheDiscount_DoesNotCountAgainstTheReceivedAmount()
    {
        var invoice = Invoice(1, 100m);

        var result = Calculate([New(1, 90m, 10m)], invoice, header: Header with { ReceiveAmt = 90m });
        var short_ = () => Calculate([New(1, 90m, 10m)], invoice, header: Header with { ReceiveAmt = 89.99m });

        result.TotalAmt.Should().Be(90m);
        Code(short_).Should().Be(ArReceiptRules.ReceiveAmtCode);
    }

    [Fact, Trait("Id", "SD-UT-709"), Trait("Rule", "SD-BR-709"), Trait("Rule", "SD-BR-705")]
    public void DeletingLines_GivesTheirAmountAndDiscountBack()
    {
        var a = Invoice(1, 100m) with { BalAmt = 0m, Status = SalesInvoiceStatus.Closed };
        var b = Invoice(2, 50m) with { BalAmt = 20m, Status = SalesInvoiceStatus.PartlyPaid };
        StoredArClear[] stored = [new(11, 1, 1, 98m, 2m), new(12, 2, 2, 30m, 0m)];

        var reversed = ArReceiptRules.Reverse(stored, Map(a, b));
        var oneLeft = ArReceiptRules.Calculate(Header, stored, [new ArClearInput(11, 1, 98m, 2m)], Map(a, b), "USD", Rounder);

        reversed.Should().Equal(new InvoiceReceipt(1, 100m, SalesInvoiceStatus.Open), new InvoiceReceipt(2, 50m, SalesInvoiceStatus.Open));
        (oneLeft.TotalAmt, oneLeft.Invoices.Single()).Should().Be((98m, new InvoiceReceipt(2, 50m, SalesInvoiceStatus.Open)));
    }

    [Fact, Trait("Id", "SD-UT-709"), Trait("Rule", "SD-BR-705")]
    public void ADeletedLine_MayComeBackWithAnotherAmount()
    {
        var invoice = Invoice(1, 100m) with { BalAmt = 0m, Status = SalesInvoiceStatus.Closed };

        var result = ArReceiptRules.Calculate(Header, [new(11, 1, 1, 100m, 0m)], [New(1, 40m)], Map(invoice), "USD", Rounder);

        result.Lines.Should().Equal(new ArClear(null, 2, 1, 40m, 0m, 0m));
        result.Invoices.Should().Equal(new InvoiceReceipt(1, 60m, SalesInvoiceStatus.PartlyPaid));
    }

    [Fact, Trait("Id", "SD-UT-713"), Trait("Rule", "SD-BR-713")]
    public void NewLines_TakeTheNextSeqAfterEverySavedLine()
    {
        var a = Invoice(1, 100m) with { BalAmt = 90m };
        var b = Invoice(2, 100m);
        var c = Invoice(3, 100m) with { BalAmt = 95m };
        StoredArClear[] stored = [new(11, 1, 1, 10m, 0m), new(12, 4, 3, 5m, 0m)];

        var result = ArReceiptRules.Calculate(
            Header, stored, [new ArClearInput(11, 1, 10m, 0m), New(2, 20m)], Map(a, b, c), "USD", Rounder);

        result.Lines.Select(l => (l.Id, l.Seq)).Should().Equal((11L, 1), ((long?)null, 5));
    }

    [Fact, Trait("Id", "SD-UT-712"), Trait("Rule", "SD-BR-712"), Trait("Rule", "SD-BR-105")]
    public void TheInvoiceStatus_FollowsItsBalance()
    {
        var invoice = Invoice(1, 100m);

        Calculate([New(1, 100m)], invoice).Invoices.Single().Status.Should().Be(SalesInvoiceStatus.Closed);
        Calculate([New(1, 1m)], invoice).Invoices.Single().Status.Should().Be(SalesInvoiceStatus.PartlyPaid);
    }

    [Fact, Trait("Id", "SD-UT-721"), Trait("Rule", "SD-BR-721")]
    public void AnInvoiceInAnotherCurrency_IsRefused()
    {
        var invoice = Invoice(1, 100m) with { CurrencyCode = "EUR" };

        Throws(() => Calculate([New(1, 10m)], invoice)).Args.Should().Equal("IV1", "USD");
    }

    [Fact, Trait("Id", "SD-UT-714"), Trait("Rule", "SD-BR-714"), Trait("Id", "SD-UT-721"), Trait("Rule", "SD-BR-721")]
    public void ASavedReceipt_KeepsItsCustomer_AndItsCurrencyWhileItHasLines()
    {
        var customer = () => ArReceiptRules.EnsureHeaderChange("CR2612000001", 8, "USD", false, Header);
        var currency = () => ArReceiptRules.EnsureHeaderChange("CR2612000001", Customer, "EUR", true, Header);

        Code(customer).Should().Be(ArReceiptRules.CustomerLockedCode);
        Code(currency).Should().Be(ArReceiptRules.CurrencyMismatchCode);
        ArReceiptRules.EnsureHeaderChange("CR2612000001", Customer, "EUR", false, Header);
    }

    [Fact, Trait("Id", "SD-UT-722"), Trait("Rule", "SD-BR-722"), Trait("Rule", "BC-BR-414")]
    public void EachLine_KeepsItsExchangeDifferenceInBaseCurrency()
    {
        // A KR company: a USD invoice of 1,000.00 at 1,382.5 received in full at 1,400 (SD-UC-029-T14)
        var header = Header with { CurrencyCode = "USD", ExchangeRate = 1400m };
        var invoice = Invoice(1, 1000m) with { ExchangeRate = 1382.5m };

        var result = ArReceiptRules.Calculate(header, [], [New(1, 1000m)], Map(invoice), "KRW", Rounder);

        result.Lines.Single().FxDiffBaseAmt.Should().Be(17500m);
        result.Invoices.Should().Equal(new InvoiceReceipt(1, 0m, SalesInvoiceStatus.Closed));
    }

    [Fact, Trait("Id", "SD-UT-722"), Trait("Rule", "SD-BR-722")]
    public void TheExchangeDifference_IsOnTheAmount_NotTheDiscount()
    {
        var header = Header with { CurrencyCode = "EUR", ExchangeRate = 1.12m };
        var invoice = Invoice(1, 100m) with { CurrencyCode = "EUR", ExchangeRate = 1.1m };

        var result = Calculate([New(1, 33.33m, 10m)], invoice, header: header);

        // 33.33 × 1.12 = 37.33, 33.33 × 1.1 = 36.66
        result.Lines.Single().FxDiffBaseAmt.Should().Be(0.67m);
    }

    private static ReceiptInvoice Invoice(long id, decimal balance) =>
        new(id, $"IV{id}", SalesInvoiceTypes.Invoice, SalesInvoiceStatus.Open, Customer, "USD", 1m, balance, balance);

    private static ArClearInput New(long invoiceId, decimal amount, decimal discount = 0m) => new(null, invoiceId, amount, discount);

    private static Dictionary<long, ReceiptInvoice> Map(params ReceiptInvoice[] invoices) => invoices.ToDictionary(i => i.Id);

    private static ArReceiptCalculation Calculate(ArClearInput[] lines, params ReceiptInvoice[] invoices) =>
        Calculate(lines, invoices, Header);

    private static ArReceiptCalculation Calculate(ArClearInput[] lines, ReceiptInvoice invoice, ArReceiptHeader header) =>
        Calculate(lines, [invoice], header);

    private static ArReceiptCalculation Calculate(ArClearInput[] lines, ReceiptInvoice[] invoices, ArReceiptHeader header) =>
        ArReceiptRules.Calculate(header, [], lines, Map(invoices), "USD", Rounder);

    private static DomainException Throws(Action action) => action.Should().Throw<DomainException>().Which;

    private static DomainException Throws(Func<object> action) => action.Should().Throw<DomainException>().Which;

    private static string Code(Action action) => Throws(action).Code;

    private static string Code(Func<object> action) => Throws(action).Code;
}
