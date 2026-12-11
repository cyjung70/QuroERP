using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>Customer statement rules (SD-BR-801, SD-BR-807, SD-BR-821). Base currency USD (2 decimals), KRW has 0.</summary>
public class CustomerStatementReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("KRW", 0)]);
    private static readonly DateOnly From = new(2026, 11, 1);
    private static readonly DateOnly To = new(2026, 12, 5);

    // ALPHA (10): invoice 1 of 500 (Oct 1) paid 100 on Oct 20, before the period; receipt RC2 on Nov 20 pays 150 + 10 discount on
    // invoice 1 and 50 on invoice 2 (200, Nov 10); the Credit Memo 3 (−100, Nov 15) has 60 applied to invoice 2 on Nov 25; invoice 1
    // gets 30 more on Dec 10, after the period. A KRW invoice of 10,000 (7.40 USD) on Nov 2. BETA (20): an invoice of 30 paid in
    // full before the period. GAMMA (30): an invoice of 40 dated after the period.
    private static readonly ArAgingDocument[] Documents =
    [
        Doc(1, 10, "ALPHA", "IV", "DN0000001", new(2026, 10, 1), 500m),
        Doc(2, 10, "ALPHA", "IV", "DN0000002", new(2026, 11, 10), 200m),
        Doc(3, 10, "ALPHA", "CM", "CM0000003", new(2026, 11, 15), -100m),
        Doc(4, 10, "ALPHA", "IV", "DN0000004", new(2026, 11, 2), 10_000m, 7.4m, "KRW"),
        Doc(5, 20, "BETA", "IV", "DN0000005", new(2026, 9, 1), 30m),
        Doc(6, 30, "GAMMA", "IV", "DN0000006", new(2026, 12, 6), 40m),
    ];

    private static readonly CustomerStatementClearing[] Clearings =
    [
        new(1, ArClearingKind.Receipt, new(2026, 10, 20), 100m, 0m, "RC0000001", "CHECK", "1001"),
        new(1, ArClearingKind.Receipt, new(2026, 11, 20), 150m, 10m, "RC0000002", "WIRE", "W-7"),
        new(2, ArClearingKind.Receipt, new(2026, 11, 20), 50m, 0m, "RC0000002", "WIRE", "W-7"),
        new(2, ArClearingKind.CreditApplied, new(2026, 11, 25), 60m, 0m, "CM0000003", null, null),
        new(3, ArClearingKind.CreditUsed, new(2026, 11, 25), 60m, 0m, "DN0000002", null, null),
        new(1, ArClearingKind.Receipt, new(2026, 12, 10), 30m, 0m, "RC0000003", "CASH", null),
        new(5, ArClearingKind.Receipt, new(2026, 9, 10), 30m, 0m, "RC0000000", "CASH", null),
    ];

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UC-039-T01"), Trait("Id", "SD-UC-039-T02"), Trait("Id", "SD-UC-039-T03"),
     Trait("Rule", "SD-BR-807")]
    public void Statements_ShowTheOpeningBalance_ThePeriodsLinesByDate_AndTheClosingBalance()
    {
        var result = CustomerStatementReport.Statements(Documents, Clearings, From, To, "USD", Rounder);

        result.Statements.Select(s => (s.CurrencyCode, s.CustomerName)).Should().Equal(("KRW", "ALPHA"), ("USD", "ALPHA"));
        var usd = result.Statements[1];
        usd.Lines.Select(l => (l.LineType, l.LineDt.Day, l.TypeNo, l.DnNo, l.InvAmt, l.RcptAmt, l.DcAmt, l.CreditAmt, l.BalAmt))
            .Should().Equal(
                ("IV", 10, "DN0000002", "DN0000002", 200m, 0m, 0m, 0m, 600m),
                ("CM", 15, "CM0000003", "CM0000003", -100m, 0m, 0m, 0m, 500m),
                // One receipt on two invoices gives a line per invoice (SD-UC-039-T02)
                ("RC", 20, "RC0000002", "DN0000001", 0m, 150m, 10m, 0m, 340m),
                ("RC", 20, "RC0000002", "DN0000002", 0m, 50m, 0m, 0m, 290m),
                // The credit lowers the invoice and raises the Credit Memo: two lines, the balance unchanged (SD-UC-039-T03)
                ("CA", 25, "CM0000003", "DN0000002", 0m, 0m, 0m, 60m, 230m),
                ("CU", 25, "DN0000002", "CM0000003", 0m, 0m, 0m, -60m, 290m));
        usd.Lines[2].PayMethod.Should().Be("WIRE");
        usd.Lines[2].RefNo.Should().Be("W-7");
        usd.Lines[0].AmtDue.Should().Be(90m, "the document's balance on the period end");
        usd.Lines[1].AmtDue.Should().Be(-40m);
        // The opening balance is invoice 1 after the October receipt; the December receipt is after the period
        usd.Amounts.Should().Be(new CustomerStatementAmounts(400m, 100m, 200m, 10m, 0m, 210m, 290m));
        usd.Lines[^1].BalAmt.Should().Be(usd.Amounts.ClosingAmt);
    }

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UC-039-T01"), Trait("Rule", "SD-BR-801")]
    public void Statements_ClosingBalance_IsAlwaysTheOpeningBalancePlusTheLines_AndTheAsOfBalance()
    {
        // A receipt line dated before its document counts on the document date
        CustomerStatementClearing[] clearings = [.. Clearings, new(2, ArClearingKind.Receipt, new(2026, 11, 5), 5m, 0m, "RC9", "CASH", null)];

        for (var from = new DateOnly(2026, 9, 1); from <= To; from = from.AddDays(3))
        {
            var result = CustomerStatementReport.Statements(Documents, clearings, from, To, "USD", Rounder);

            foreach (var s in result.Statements)
            {
                var a = s.Amounts;
                (a.OpeningAmt + a.InvAmt - a.PayAmt).Should().Be(a.ClosingAmt, $"from {from}");
                a.PayAmt.Should().Be(a.RcptAmt + a.DcAmt + a.CreditAmt);
                (s.Lines.Count == 0 ? a.OpeningAmt : s.Lines[^1].BalAmt).Should().Be(a.ClosingAmt);
                a.ClosingAmt.Should().Be(Documents
                    .Where(d => d.CustomerId == s.CustomerId && d.CurrencyCode == s.CurrencyCode && d.DnDt <= To)
                    .Sum(d => ArAgingReport.BalanceOf(d, clearings.Select(c => c.ToArClearing()), To)));
            }
        }
        var early = CustomerStatementReport.Statements(Documents, clearings, new(2026, 11, 8), To, "USD", Rounder);
        early.Statements.Single(s => s.CurrencyCode == "USD").Lines
            .Should().Contain(l => l.TypeNo == "RC9" && l.LineDt == new DateOnly(2026, 11, 10));
    }

    [Fact, Trait("Id", "SD-UT-807"), Trait("Rule", "SD-BR-807")]
    public void Statements_LeaveOutCustomersWithoutAnOpeningBalanceOrALine_AndAgeTheClosingBalance()
    {
        var result = CustomerStatementReport.Statements(Documents, Clearings, From, To, "USD", Rounder);

        result.Statements.Should().NotContain(s => s.CustomerName == "BETA" || s.CustomerName == "GAMMA");
        // Invoice 1 (due Oct 31) is 35 days old, invoice 2 (due Dec 10) current, the Credit Memo 20 days from its date
        result.Statements.Single(s => s.CurrencyCode == "USD").Aging.Should().Be(new CustomerStatementAging(90m, -40m, 240m, 0m, 0m));
    }

    [Fact, Trait("Id", "SD-UT-821"), Trait("Rule", "SD-BR-821")]
    public void Statements_TotalPerCurrency_AndInTheBaseCurrencyByEachDocumentsShare()
    {
        var result = CustomerStatementReport.Statements(Documents, Clearings, From, To, "USD", Rounder);

        result.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.ClosingAmt)).Should().Equal(("KRW", 10_000m), ("USD", 290m));
        result.BaseTotal.Should().Be(new CustomerStatementAmounts(400m, 107.4m, 200m, 10m, 0m, 210m, 297.4m));
    }

    [Fact, Trait("Id", "SD-UT-801"), Trait("Id", "SD-UC-038-T03"), Trait("Rule", "SD-BR-801")]
    public void APeriodEndAfterToday_GivesEachDocumentItsCurrentBalance()
    {
        var result = CustomerStatementReport.Statements(Documents, Clearings, new(2026, 1, 1), new(2027, 12, 31), "USD", Rounder);

        // Every line counts, the December receipt too
        result.Statements.Single(s => s.CurrencyCode == "USD" && s.CustomerId == 10).Lines.Where(l => l.AmtDue is not null)
            .Select(l => (l.DnNo, l.AmtDue)).Should().Equal(("DN0000001", 210m), ("DN0000002", 90m), ("CM0000003", -40m));
    }

    [Fact, Trait("Id", "SD-UT-807"), Trait("Id", "SD-UC-038-T01"), Trait("Rule", "SD-BR-807")]
    public void Summarize_CountsTheMaxInCustomers_SoACustomersCurrencyRowsAreNotCut()
    {
        ArAgingDocument[] documents = [.. Documents, Doc(7, 40, "DELTA", "IV", "DN0000007", new(2026, 11, 3), 70m)];

        var all = CustomerStatementReport.Summarize(documents, Clearings, To, 200, "USD", Rounder);
        var one = CustomerStatementReport.Summarize(documents, Clearings, To, 1, "USD", Rounder);

        all.Rows.Select(r => (r.CurrencyCode, r.CustomerName, r.BalAmt)).Should().Equal(
            ("KRW", "ALPHA", 10_000m), ("USD", "ALPHA", 290m), ("USD", "DELTA", 70m));
        one.Rows.Select(r => (r.CurrencyCode, r.CustomerName, r.BalAmt)).Should().Equal(("KRW", "ALPHA", 10_000m), ("USD", "ALPHA", 290m));
        one.CurrencyTotals.Select(t => (t.CurrencyCode, t.Amounts.ClosingAmt)).Should().Equal(("KRW", 10_000m), ("USD", 290m));
        one.BaseTotal.ClosingAmt.Should().Be(297.4m);
    }

    [Theory, Trait("Id", "SD-UT-807")]
    [InlineData(null, 200), InlineData(0, 200), InlineData(-1, 200), InlineData(1, 1), InlineData(500, 500)]
    public void RowsOf_Is200WithoutAPositiveNumber(int? rows, int expected) => CustomerStatementReport.RowsOf(rows).Should().Be(expected);

    [Fact, Trait("Id", "SD-UT-807")]
    public void Period_IsTheLast120DaysToToday_AndAStartAfterTheEndIsTheEnd()
    {
        var today = new DateOnly(2026, 12, 9);

        CustomerStatementReport.Period(null, null, today).Should().Be((today.AddDays(-120), today));
        CustomerStatementReport.Period(null, To, today).Should().Be((To.AddDays(-120), To));
        CustomerStatementReport.Period(From, To, today).Should().Be((From, To));
        CustomerStatementReport.Period(To.AddDays(1), To, today).Should().Be((To, To));
    }

    private static ArAgingDocument Doc(
        long id, long customerId, string name, string type, string dnNo, DateOnly dnDt, decimal total, decimal? baseTotal = null,
        string currency = "USD") =>
        new(id, customerId, name, type, dnNo, dnDt, dnDt.AddDays(30), total, baseTotal ?? total, currency);
}
