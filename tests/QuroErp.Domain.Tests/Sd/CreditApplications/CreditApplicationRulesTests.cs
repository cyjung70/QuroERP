using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.CreditApplications;
using QuroErp.Domain.Sd.SalesInvoices;

namespace QuroErp.Domain.Tests.Sd.CreditApplications;

/// <summary>Credit Memo application rules (SD-UC-030, docs/business-rules/SD/credit-apply.md), one test or more per rule.</summary>
public class CreditApplicationRulesTests
{
    private const long Customer = 7;
    private const long InvoiceId = 1;
    private static readonly DateOnly Day = new(2026, 12, 5);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("EUR", 2), new Currency("KRW", 0)]);
    private static readonly ApplyDocument Invoice =
        new(InvoiceId, "IV1", SalesInvoiceTypes.Invoice, SalesInvoiceStatus.Open, Customer, "USD", 1m, 100m, 100m);

    [Theory, Trait("Id", "SD-UT-251"), Trait("Rule", "SD-BR-251")]
    [InlineData("customer")]
    [InlineData("voidCreditMemo")]
    [InlineData("noCredit")]
    [InlineData("notACreditMemo")]
    [InlineData("voidInvoice")]
    [InlineData("paidInvoice")]
    public void ACreditMemo_GoesOnlyToAnOpenInvoiceOfItsCustomer_AndOnlyWithCreditLeft(string bad)
    {
        var cm = CreditMemo(10, -50m);
        var invoice = Invoice;
        switch (bad)
        {
            case "customer": cm = cm with { CustomerId = 8 }; break;
            case "voidCreditMemo": cm = cm with { Status = SalesInvoiceStatus.Void, TotDnAmt = 0m, BalAmt = 0m }; break;
            case "noCredit": cm = cm with { BalAmt = 0m }; break;
            case "notACreditMemo": cm = cm with { Type = SalesInvoiceTypes.Invoice, BalAmt = 50m }; break;
            case "voidInvoice": invoice = invoice with { Status = SalesInvoiceStatus.Void, BalAmt = 0m }; break;
            case "paidInvoice": invoice = invoice with { BalAmt = 0m }; break;
        }

        var act = () => Calculate(invoice, [], [New(10, 5m)], cm);

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditApplicationRules.DocumentCode && (string)e.Args[0] == "CM10" && (string)e.Args[1] == "IV1");
    }

    [Fact, Trait("Id", "SD-UT-251")]
    public void AnUnknownCreditMemo_IsNotFound()
    {
        var act = () => Calculate(Invoice, [], [New(99, 5m)]);

        act.Should().Throw<DomainException>().Which.Code.Should().Be(CreditApplicationRules.NotFoundCode);
    }

    [Theory, Trait("Id", "SD-UT-252"), Trait("Rule", "SD-BR-252")]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(50.01)]
    public void TheAmount_IsAboveZero_AndNotAboveTheCreditLeft(decimal amount)
    {
        var act = () => Calculate(Invoice, [], [New(10, amount)], CreditMemo(10, -50m));

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditApplicationRules.AmountCode && (string)e.Args[0] == "CM10" && (decimal)e.Args[2] == 50m
                 && (decimal)e.Args[3] == 100m);
    }

    [Fact, Trait("Id", "SD-UT-252"), Trait("Rule", "SD-BR-252")]
    public void TheAmount_IsNotAboveTheInvoiceBalance_CountingTheLinesBeforeIt()
    {
        var act = () => Calculate(Invoice with { BalAmt = 60m }, [], [New(10, 40m), New(11, 30m)], CreditMemo(10, -50m), CreditMemo(11, -50m));

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditApplicationRules.AmountCode && (string)e.Args[0] == "CM11" && (decimal)e.Args[3] == 20m);
    }

    [Fact, Trait("Id", "SD-UT-253"), Trait("Rule", "SD-BR-253")]
    public void ANewLine_TakesTheAmountOffTheInvoice_AndAddsItToTheCreditMemoBalance()
    {
        var result = Calculate(Invoice, [], [New(10, 30m)], CreditMemo(10, -50m));

        result.Documents.Should().Equal(
            new DocumentBalance(InvoiceId, 70m, SalesInvoiceStatus.PartlyPaid),
            new DocumentBalance(10, -20m, SalesInvoiceStatus.PartlyPaid));
        result.Added.Should().Equal(new CmClear(10, Day, 30m, 50m, 0m));
    }

    [Fact, Trait("Id", "SD-UT-253"), Trait("Rule", "SD-BR-253")]
    public void ADeletedLine_GivesTheAmountBackToBoth_AndTheLastOneTakesTheHeader()
    {
        // The invoice 100 took 30 from CM10 (total -50), so their balances are 70 and -20
        var stored = new StoredCmClear(5, 10, Day.AddDays(-1), 30m, 50m);

        var result = Calculate(Invoice with { BalAmt = 70m }, [stored], [], CreditMemo(10, -50m) with { BalAmt = -20m });

        result.DeletedLineIds.Should().Equal(5);
        result.Documents.Should().Equal(
            new DocumentBalance(InvoiceId, 100m, SalesInvoiceStatus.Open),
            new DocumentBalance(10, -50m, SalesInvoiceStatus.Open));
        (result.TotalAmt, result.ClsDt).Should().Be((0m, (DateOnly?)null));
    }

    [Fact, Trait("Id", "SD-UT-254"), Trait("Rule", "SD-BR-254")]
    public void ACreditMemo_IsOnTheApplicationOnce()
    {
        var stored = new StoredCmClear(5, 10, Day, 10m, 50m);
        var twiceNew = () => Calculate(Invoice, [], [New(10, 5m), New(10, 5m)], CreditMemo(10, -50m));
        var savedAndNew = () => Calculate(Invoice with { BalAmt = 90m }, [stored], [Keep(stored), New(10, 5m)], CreditMemo(10, -40m));
        var savedTwice = () => Calculate(Invoice with { BalAmt = 90m }, [stored], [Keep(stored), Keep(stored)], CreditMemo(10, -40m));

        twiceNew.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditApplicationRules.DuplicateCode && (string)e.Args[0] == "CM10");
        savedAndNew.Should().Throw<DomainException>().Which.Code.Should().Be(CreditApplicationRules.DuplicateCode);
        savedTwice.Should().Throw<DomainException>().Which.Code.Should().Be(CreditApplicationRules.DuplicateCode);
    }

    [Fact, Trait("Id", "SD-UT-254")]
    public void ADeletedCreditMemo_MayComeBackAsANewLine()
    {
        var stored = new StoredCmClear(5, 10, Day.AddDays(-3), 10m, 50m);

        var result = Calculate(Invoice with { BalAmt = 90m }, [stored], [New(10, 50m)], CreditMemo(10, -50m) with { BalAmt = -40m });

        result.Added.Should().Equal(new CmClear(10, Day, 50m, 50m, 0m));
        result.Documents.Should().Contain(new DocumentBalance(10, 0m, SalesInvoiceStatus.Closed));
    }

    [Theory, Trait("Id", "SD-UT-255"), Trait("Rule", "SD-BR-255")]
    [InlineData(10L, 11)]
    [InlineData(11L, 10)]
    public void ASavedLine_CannotChange(long creditMemoId, decimal amount)
    {
        var stored = new StoredCmClear(5, 10, Day, 10m, 50m);

        var act = () => Calculate(
            Invoice with { BalAmt = 90m }, [stored], [new CmClearInput(5, creditMemoId, amount)], CreditMemo(10, -40m), CreditMemo(11, -50m));

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditApplicationRules.SavedLineCode && (string)e.Args[0] == "CM10");
    }

    [Fact, Trait("Id", "SD-UT-255")]
    public void ALineIdNotOnTheApplication_IsRefused()
    {
        var act = () => Calculate(Invoice, [], [new CmClearInput(77, 10, 5m)], CreditMemo(10, -50m));

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditApplicationRules.SavedLineCode && (long)e.Args[0] == 77);
    }

    [Fact, Trait("Id", "SD-UT-256"), Trait("Rule", "SD-BR-256")]
    public void TheHeaderTotal_IsTheSumOfTheLinesThatStay()
    {
        var first = new StoredCmClear(5, 10, Day.AddDays(-2), 10m, 50m);
        var second = new StoredCmClear(6, 11, Day.AddDays(-1), 20m, 20m);

        var result = Calculate(
            Invoice with { BalAmt = 70m }, [first, second], [Keep(first), New(12, 15m)], CreditMemo(10, -40m), CreditMemo(11, 0m) with
            {
                TotDnAmt = -20m,
            }, CreditMemo(12, -15m));

        result.TotalAmt.Should().Be(25m);
        result.DeletedLineIds.Should().Equal(6);
        result.Documents.Should().Contain(new DocumentBalance(InvoiceId, 75m, SalesInvoiceStatus.PartlyPaid));
    }

    [Fact, Trait("Id", "SD-UT-257"), Trait("Rule", "SD-BR-257")]
    public void NewLines_TakeTheApplyDate_AndTheHeaderShowsTheLastLineThatStays()
    {
        var first = new StoredCmClear(5, 10, Day.AddDays(-5), 10m, 50m);
        var second = new StoredCmClear(6, 11, Day.AddDays(-2), 10m, 50m);
        var memos = new[] { CreditMemo(10, -40m), CreditMemo(11, -40m), CreditMemo(12, -50m) };

        Calculate(Invoice with { BalAmt = 80m }, [first, second], [Keep(first), Keep(second), New(12, 5m)], memos).ClsDt.Should().Be(Day);
        Calculate(Invoice with { BalAmt = 80m }, [first, second], [Keep(first)], memos).ClsDt.Should().Be(Day.AddDays(-5));
        var noDate = () => CreditApplicationRules.Calculate(Invoice, default, [], [New(12, 5m)], Map(memos), "USD", Rounder);
        noDate.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditApplicationRules.RequiredCode && (string)e.Args[0] == "clsDt");
    }

    [Fact, Trait("Id", "SD-UT-258"), Trait("Rule", "SD-BR-258")]
    public void ALine_KeepsTheCreditLeftBeforeIt_AndTheAmountIsRounded()
    {
        var result = Calculate(Invoice, [], [New(10, 12.345m)], CreditMemo(10, -50m) with { BalAmt = -30m });

        result.Added.Single().Should().Be(new CmClear(10, Day, 12.35m, 30m, 0m));
    }

    [Fact, Trait("Id", "SD-UT-262"), Trait("Rule", "SD-BR-262")]
    public void ACreditMemoInAnotherCurrency_IsRefused()
    {
        var act = () => Calculate(Invoice, [], [New(10, 5m)], CreditMemo(10, -50m) with { CurrencyCode = "EUR" });

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditApplicationRules.CurrencyCode && (string)e.Args[1] == "EUR" && (string)e.Args[2] == "USD");
    }

    [Fact, Trait("Id", "SD-UT-262"), Trait("Id", "BC-UT-414"), Trait("Rule", "BC-BR-414")]
    public void TheExchangeDifference_IsTheAmountAtTheCreditMemoRateMinusTheInvoiceRate()
    {
        var invoice = Invoice with { CurrencyCode = "EUR", ExchangeRate = 1.1m };
        var cm = CreditMemo(10, -50m) with { CurrencyCode = "EUR", ExchangeRate = 1.12m };

        var result = Calculate(invoice, [], [New(10, 33.33m)], cm);

        // 33.33 × 1.12 = 37.33, 33.33 × 1.1 = 36.66
        result.Added.Single().FxDiffBaseAmt.Should().Be(0.67m);
    }

    [Theory, Trait("Id", "SD-UT-259")]
    [InlineData("I", "I")]
    [InlineData(" c ", "C")]
    [InlineData(null, "I")]
    [InlineData(" ", "I")]
    public void ThePath_IsIOrC_AndIWithoutOne(string? flag, string expected) => CreditApplicationRules.Flag(flag).Should().Be(expected);

    [Theory, Trait("Id", "SD-UT-259")]
    [InlineData("X")]
    [InlineData("IC")]
    public void AnotherPath_IsRefused(string flag)
    {
        var act = () => CreditApplicationRules.Flag(flag);

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditApplicationRules.RequiredCode && (string)e.Args[0] == "applyFlag");
    }

    [Fact, Trait("Id", "SD-UT-260"), Trait("Rule", "SD-BR-260")]
    public void TheHistoryIds_AreCommaSeparated_AndRepeatedIdsCountOnce() =>
        CreditApplicationRules.HistoryIds(" 12, 7,12 ,,3").Should().Equal(12L, 7L, 3L);

    [Theory, Trait("Id", "SD-UT-260")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ")]
    [InlineData("1,x")]
    [InlineData("0")]
    [InlineData("-4")]
    [InlineData("+4")]
    [InlineData("99999999999999999999")]
    public void BadOrMissingHistoryIds_AreRefused(string? ids)
    {
        var act = () => CreditApplicationRules.HistoryIds(ids);

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CreditApplicationRules.RequiredCode && (string)e.Args[0] == "salesInvoiceIds");
    }

    [Fact, Trait("Id", "SD-UT-260")]
    public void TheHistory_TakesAtMost200Invoices()
    {
        var ids = (int count) => string.Join(',', Enumerable.Range(1, count));

        CreditApplicationRules.HistoryIds(ids(CreditApplicationRules.MaxHistoryInvoices)).Should().HaveCount(200);
        FluentActions.Invoking(() => CreditApplicationRules.HistoryIds(ids(201))).Should().Throw<DomainException>();
    }

    [Fact]
    public void NothingNewAndNothingDeleted_ChangesNoDocument()
    {
        var stored = new StoredCmClear(5, 10, Day, 10m, 50m);

        var result = Calculate(Invoice with { BalAmt = 90m }, [stored], [Keep(stored)], CreditMemo(10, -40m));

        (result.Added.Count, result.DeletedLineIds.Count, result.Documents.Count, result.TotalAmt, result.ClsDt)
            .Should().Be((0, 0, 0, 10m, (DateOnly?)Day));
    }

    private static ApplyDocument CreditMemo(long id, decimal balance) =>
        new(id, $"CM{id}", SalesInvoiceTypes.CreditMemo, SalesInvoiceStatus.Open, Customer, "USD", 1m, Math.Min(balance, -50m), balance);

    private static CmClearInput New(long creditMemoId, decimal amount) => new(null, creditMemoId, amount);

    private static CmClearInput Keep(StoredCmClear line) => new(line.Id, line.CreditMemoId, line.ClsAmt);

    private static Dictionary<long, ApplyDocument> Map(params ApplyDocument[] documents) => documents.ToDictionary(d => d.Id);

    private static CreditApplicationCalculation Calculate(
        ApplyDocument invoice, StoredCmClear[] stored, CmClearInput[] lines, params ApplyDocument[] creditMemos) =>
        CreditApplicationRules.Calculate(invoice, Day, stored, lines, Map(creditMemos), "USD", Rounder);
}
