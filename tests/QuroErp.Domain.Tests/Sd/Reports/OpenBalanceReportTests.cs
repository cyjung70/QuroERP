using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Open balance report rules (SD-UC-041): the rows with a current balance, their columns and totals (SD-BR-809, SD-BR-821).</summary>
public class OpenBalanceReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);

    // Invoice 1 (500): receipt 150 + 10 discount and 100 more, 60 of the Credit Memo applied → 180. Invoice 2 (200) fully paid → 0.
    // Credit Memo 3 (−100) with 60 applied → −40. Invoice 4 in KRW (10,000 = 7.40 USD) with 2,500 paid → 7,500.
    private static readonly OpenBalanceInvoice[] Documents =
    [
        new(4, "IV", "DN0000004", new(2026, 11, 1), 10_000m, 7.4m, 7_500m, "KRW"),
        new(1, "IV", "DN0000001", new(2026, 10, 2), 500m, 500m, 180m, "USD"),
        new(2, "IV", "DN0000002", new(2026, 10, 5), 200m, 200m, 0m, "USD"),
        new(3, "CM", "CM2610000001", new(2026, 10, 3), -100m, -100m, -40m, "USD"),
    ];

    private static readonly OpenBalanceClearing[] Clearings =
    [
        new(1, ArClearingKind.Receipt, 150m, 10m),
        new(1, ArClearingKind.Receipt, 100m, 0m),
        new(1, ArClearingKind.CreditApplied, 60m, 0m),
        new(2, ArClearingKind.Receipt, 200m, 0m),
        new(3, ArClearingKind.CreditUsed, 60m, 0m),
        new(4, ArClearingKind.Receipt, 2_500m, 0m),
    ];

    [Fact, Trait("Id", "SD-UT-809"), Trait("Id", "SD-UC-041-T01"), Trait("Rule", "SD-BR-809")]
    public void ADocumentWithA0Balance_IsLeftOut_AndTheRestAreByCurrencyAndDocumentDate()
    {
        var result = OpenBalanceReport.Build(Documents, Clearings, "USD", Rounder);

        result.Rows.Select(r => (r.CurrencyCode, r.DnNo)).Should().Equal(
            ("KRW", "DN0000004"), ("USD", "DN0000001"), ("USD", "CM2610000001"));
    }

    [Fact, Trait("Id", "SD-UT-809"), Trait("Id", "SD-UC-041-T02"), Trait("Rule", "SD-BR-809")]
    public void TheColumns_ArePaymentDiscountAndAppliedCredit_SoThatTheyLeadToTheBalance()
    {
        var result = OpenBalanceReport.Build(Documents, Clearings, "USD", Rounder);

        var invoice = result.Rows.Single(r => r.DocumentId == 1).Amounts;
        invoice.Should().Be(new OpenBalanceAmounts(500m, 250m, 10m, 60m, 180m));
        // A Credit Memo's own applied amount is negative, so −100 − (−60) = −40
        var memo = result.Rows.Single(r => r.DocumentId == 3).Amounts;
        memo.Should().Be(new OpenBalanceAmounts(-100m, 0m, 0m, -60m, -40m));
        foreach (var a in result.Rows.Select(r => r.Amounts))
        {
            (a.TotAmt - a.PayAmt - a.DcAmt - a.CreditAmt).Should().Be(a.BalAmt);
        }
    }

    [Fact, Trait("Id", "SD-UT-809"), Trait("Id", "SD-UC-041-T03"), Trait("Rule", "SD-BR-809")]
    public void TheBalanceTotalOfACurrency_IsTheSumOfTheStoredBalances_LikeTheCustomerScreen()
    {
        var result = OpenBalanceReport.Build(Documents, Clearings, "USD", Rounder);

        // SD-BR-308: the customer's balance is sum(bal_amt) of its documents, 0 balances adding nothing
        result.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.BalAmt)).Should().Equal(
            ("KRW", Documents.Where(d => d.CurrencyCode == "KRW").Sum(d => d.BalAmt)),
            ("USD", Documents.Where(d => d.CurrencyCode == "USD").Sum(d => d.BalAmt)));
        result.CurrencyTotals.Single(t => t.CurrencyCode == "USD").Amounts.Should().Be(new OpenBalanceAmounts(400m, 250m, 10m, 0m, 140m));
    }

    [Fact, Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public void TheBaseTotal_TakesEachDocumentsBaseTotal_InTheShareOfItsAmounts()
    {
        var result = OpenBalanceReport.Build(Documents, Clearings, "USD", Rounder);

        // KRW: 7.40 × 2,500 / 10,000 = 1.85 paid and 7.40 × 7,500 / 10,000 = 5.55 open
        result.BaseTotal.Should().Be(new OpenBalanceAmounts(407.4m, 251.85m, 10m, 0m, 145.55m));
    }

    [Fact, Trait("Id", "SD-UT-809"), Trait("Rule", "SD-BR-809")]
    public void NoOpenDocument_GivesNoRows_AndZeroTotals()
    {
        var result = OpenBalanceReport.Build([Documents[2]], Clearings, "USD", Rounder);

        result.Rows.Should().BeEmpty();
        result.CurrencyTotals.Should().BeEmpty();
        result.BaseTotal.Should().Be(OpenBalanceAmounts.Zero);
    }
}
