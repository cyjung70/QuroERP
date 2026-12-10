using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// A clearing line of a document with its own line date (SD-BR-801, SD-BR-257) and what the statement shows of it (SD-BR-807):
/// SourceNo is the receipt number of a receipt line, the Credit Memo number of a credit applied to an invoice and the invoice number
/// of a Credit Memo's own applied amount; PayMethod and RefNo are the receipt's. DcAmt is 0 on a Credit Memo line.
/// </summary>
public sealed record CustomerStatementClearing(
    long DocumentId, ArClearingKind Kind, DateOnly ClsDt, decimal ClsAmt, decimal DcAmt, string? SourceNo, string? PayMethod,
    string? RefNo)
{
    /// <summary>The line as the as-of balance counts it: the amount plus the discount (SD-BR-801).</summary>
    public ArClearing ToArClearing() => new(DocumentId, Kind, ClsDt, ClsAmt + DcAmt);
}

/// <summary>The kinds of a statement line (SD-BR-807).</summary>
public static class CustomerStatementLineType
{
    /// <summary>An invoice dated in the period.</summary>
    public const string Invoice = "IV";

    /// <summary>A Credit Memo dated in the period (negative).</summary>
    public const string CreditMemo = "CM";

    /// <summary>A receipt line on a document, with its discount.</summary>
    public const string Receipt = "RC";

    /// <summary>A Credit Memo applied to an invoice: lowers the invoice.</summary>
    public const string CreditApplied = "CA";

    /// <summary>The Credit Memo's own applied amount: raises the (negative) Credit Memo.</summary>
    public const string CreditUsed = "CU";

    /// <summary>The order of the kinds on one date: documents first, then what clears them.</summary>
    public static IReadOnlyList<string> All { get; } = [Invoice, CreditMemo, Receipt, CreditApplied, CreditUsed];
}

/// <summary>
/// A line of a statement (SD-BR-807). DnNo is the document the line belongs to; TypeNo the document's own number on a document line,
/// else the receipt or the other document of the credit. InvAmt is the document amount on a document line; AmtDue its balance at the
/// period end. PayAmt = RcptAmt + DcAmt + CreditAmt is what the line clears from its document. BalAmt is the running balance after
/// the line: the previous one + InvAmt − PayAmt.
/// </summary>
public sealed record CustomerStatementLine(
    string LineType, DateOnly LineDt, string TypeNo, string DnNo, DateOnly? DueDt, decimal InvAmt, decimal? AmtDue, decimal RcptAmt,
    decimal DcAmt, decimal CreditAmt, decimal PayAmt, decimal BalAmt, string? PayMethod, string? RefNo);

/// <summary>
/// The amounts of a statement or total (SD-BR-807): the opening balance (the day before the period), the documents, receipts,
/// discounts and credit of the period, what they cleared (PayAmt) and the closing balance = opening + InvAmt − PayAmt.
/// </summary>
public sealed record CustomerStatementAmounts(
    decimal OpeningAmt, decimal InvAmt, decimal RcptAmt, decimal DcAmt, decimal CreditAmt, decimal PayAmt, decimal ClosingAmt)
{
    public static CustomerStatementAmounts Zero { get; } = new(0, 0, 0, 0, 0, 0, 0);

    public CustomerStatementAmounts Add(CustomerStatementAmounts o) => new(
        OpeningAmt + o.OpeningAmt, InvAmt + o.InvAmt, RcptAmt + o.RcptAmt, DcAmt + o.DcAmt, CreditAmt + o.CreditAmt, PayAmt + o.PayAmt,
        ClosingAmt + o.ClosingAmt);
}

/// <summary>The closing balance by age (SD-BR-802 with the default 30 days): Current, 1–30, 31–60, 61–90, over 90.</summary>
public sealed record CustomerStatementAging(decimal CurAmt, decimal OneAmt, decimal TwoAmt, decimal ThreeAmt, decimal FourAmt)
{
    public static CustomerStatementAging Zero { get; } = new(0, 0, 0, 0, 0);

    public CustomerStatementAging Add(int bucket, decimal amount) => new(
        CurAmt + (bucket == 0 ? amount : 0), OneAmt + (bucket == 1 ? amount : 0), TwoAmt + (bucket == 2 ? amount : 0),
        ThreeAmt + (bucket == 3 ? amount : 0), FourAmt + (bucket == 4 ? amount : 0));
}

/// <summary>One customer's statement in one document currency (SD-BR-807, SD-BR-821).</summary>
public sealed record CustomerStatement(
    long CustomerId, string CustomerName, string CurrencyCode, CustomerStatementAmounts Amounts, CustomerStatementAging Aging,
    IReadOnlyList<CustomerStatementLine> Lines);

/// <summary>A customer of one currency with its balance on the period end (SD-BR-807).</summary>
public sealed record CustomerStatementCustomer(long CustomerId, string CustomerName, string CurrencyCode, decimal BalAmt);

/// <summary>A currency's total (SD-BR-821).</summary>
public sealed record CustomerStatementCurrencyTotal(string CurrencyCode, CustomerStatementAmounts Amounts);

/// <summary>The customer list: its rows, the balance per currency and in the base currency (SD-BR-821).</summary>
public sealed record CustomerStatementSummary(
    IReadOnlyList<CustomerStatementCustomer> Rows, IReadOnlyList<CustomerStatementCurrencyTotal> CurrencyTotals,
    CustomerStatementAmounts BaseTotal);

/// <summary>The statements, a total per currency and the total in the base currency (SD-BR-821).</summary>
public sealed record CustomerStatementResult(
    IReadOnlyList<CustomerStatement> Statements, IReadOnlyList<CustomerStatementCurrencyTotal> CurrencyTotals,
    CustomerStatementAmounts BaseTotal);

/// <summary>Customer statement list and statements (SD-BR-801, SD-BR-807, SD-BR-821).</summary>
public static class CustomerStatementReport
{
    /// <summary>The most customers without a condition (spec field Rows).</summary>
    public const int DefaultRows = 200;

    /// <summary>Days before the period end where the default period starts (spec field FromDt).</summary>
    public const int DefaultDays = 120;

    /// <summary>The most customers of the query: 200 when not given or not a positive number.</summary>
    public static int RowsOf(int? rows) => rows is > 0 ? rows.Value : DefaultRows;

    /// <summary>
    /// The period, both days included: the end is today without it, the start 120 days before the end without it, and a start after
    /// the end is the end.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? today;
        var start = from ?? end.AddDays(-DefaultDays);
        return (start > end ? end : start, end);
    }

    /// <summary>
    /// SD-BR-807: per document currency and customer the balance on the as-of date (SD-BR-801) when not 0, by currency then customer
    /// name. maxCustomers counts customers, not rows: the first customers by name keep every currency row they have.
    /// </summary>
    public static CustomerStatementSummary Summarize(
        IEnumerable<ArAgingDocument> documents, IEnumerable<CustomerStatementClearing> clearings, DateOnly asOf, int maxCustomers,
        string baseCurrencyCode, IAmountRounder rounder)
    {
        var byDocument = clearings.ToLookup(c => c.DocumentId);
        var open = documents
            .Where(d => d.DnDt <= asOf)
            .Select(d => (Document: d, Balance: Balance(d, byDocument[d.Id], asOf)))
            .Where(d => d.Balance != 0)
            .ToList();
        var rows = open
            .GroupBy(d => (d.Document.CurrencyCode, d.Document.CustomerId))
            .Select(g => new CustomerStatementCustomer(g.Key.CustomerId, g.First().Document.CustomerName, g.Key.CurrencyCode, g.Sum(d => d.Balance)))
            .Where(r => r.BalAmt != 0)
            .ToList();
        var customers = rows
            .Select(r => (r.CustomerName, r.CustomerId))
            .Distinct()
            .OrderBy(c => c.CustomerName, StringComparer.Ordinal)
            .ThenBy(c => c.CustomerId)
            .Take(maxCustomers)
            .Select(c => c.CustomerId)
            .ToHashSet();
        var shown = rows
            .Where(r => customers.Contains(r.CustomerId))
            .OrderBy(r => r.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(r => r.CustomerName, StringComparer.Ordinal)
            .ThenBy(r => r.CustomerId)
            .ToList();
        var keys = shown.Select(r => (r.CurrencyCode, r.CustomerId)).ToHashSet();
        var shownDocuments = open.Where(d => keys.Contains((d.Document.CurrencyCode, d.Document.CustomerId))).ToList();
        return new(
            shown,
            [
                .. shown.GroupBy(r => r.CurrencyCode)
                    .OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => new CustomerStatementCurrencyTotal(g.Key, Closing(g.Sum(r => r.BalAmt)))),
            ],
            Closing(shownDocuments.Sum(d => BaseOf(d.Document, d.Balance, baseCurrencyCode, rounder))));
    }

    /// <summary>
    /// SD-BR-807: the statement of each customer and currency for the period: the opening balance (SD-BR-801 the day before the
    /// period), the invoices and Credit Memos dated in it, the receipt lines (with discount) and credit applications whose line date
    /// is in it, and the closing balance (SD-BR-801 on the period end). Lines are by date; on one date documents come first, then
    /// receipts and credit, then by number. A line dated before its document counts on the document date, so the closing balance is
    /// always the opening balance plus the lines. Customers without an opening balance or a line are left out.
    /// </summary>
    public static CustomerStatementResult Statements(
        IEnumerable<ArAgingDocument> documents, IEnumerable<CustomerStatementClearing> clearings, DateOnly from, DateOnly to,
        string baseCurrencyCode, IAmountRounder rounder)
    {
        var byDocument = clearings.ToLookup(c => c.DocumentId);
        var before = from.AddDays(-1);
        var statements = new List<CustomerStatement>();
        var baseTotal = CustomerStatementAmounts.Zero;
        foreach (var group in documents
            .Where(d => d.DnDt <= to)
            .GroupBy(d => (d.CurrencyCode, d.CustomerId))
            .OrderBy(g => g.Key.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(g => g.First().CustomerName, StringComparer.Ordinal)
            .ThenBy(g => g.Key.CustomerId))
        {
            decimal opening = 0, closing = 0, baseOpening = 0, baseClosing = 0;
            var aging = CustomerStatementAging.Zero;
            var lines = new List<(CustomerStatementLine Line, decimal Base, decimal BaseRcpt, decimal BaseDc, decimal BaseCredit)>();
            foreach (var d in group)
            {
                var own = byDocument[d.Id].ToList();
                var openBalance = d.DnDt <= before ? Balance(d, own, before) : 0;
                var closeBalance = Balance(d, own, to);
                opening += openBalance;
                closing += closeBalance;
                baseOpening += BaseOf(d, openBalance, baseCurrencyCode, rounder);
                baseClosing += BaseOf(d, closeBalance, baseCurrencyCode, rounder);
                if (closeBalance != 0)
                {
                    aging = aging.Add(ArAgingReport.BucketOf(ArAgingReport.AgeOf(d, to), ArAgingReport.DefaultDays), closeBalance);
                }
                if (d.DnDt >= from)
                {
                    var type = d.IsCreditMemo ? CustomerStatementLineType.CreditMemo : CustomerStatementLineType.Invoice;
                    lines.Add((new(type, d.DnDt, d.DnNo, d.DnNo, d.DueDt, d.TotAmt, closeBalance, 0, 0, 0, 0, 0, null, null),
                        d.TotBaseAmt, 0, 0, 0));
                }
                foreach (var c in own)
                {
                    var lineDt = c.ClsDt > d.DnDt ? c.ClsDt : d.DnDt;
                    if (lineDt < from || lineDt > to)
                    {
                        continue;
                    }
                    var line = LineOf(d, c, lineDt);
                    lines.Add((line, 0, BaseOf(d, line.RcptAmt, baseCurrencyCode, rounder), BaseOf(d, line.DcAmt, baseCurrencyCode, rounder),
                        BaseOf(d, line.CreditAmt, baseCurrencyCode, rounder)));
                }
            }
            if (opening == 0 && lines.Count == 0)
            {
                continue;
            }

            var running = opening;
            var ordered = new List<CustomerStatementLine>();
            foreach (var (line, _, _, _, _) in lines
                .OrderBy(l => l.Line.LineDt)
                .ThenBy(l => Rank(l.Line.LineType))
                .ThenBy(l => l.Line.TypeNo, StringComparer.Ordinal)
                .ThenBy(l => l.Line.DnNo, StringComparer.Ordinal))
            {
                running += line.InvAmt - line.PayAmt;
                ordered.Add(line with { BalAmt = running });
            }
            var amounts = new CustomerStatementAmounts(
                opening, lines.Sum(l => l.Line.InvAmt), lines.Sum(l => l.Line.RcptAmt), lines.Sum(l => l.Line.DcAmt),
                lines.Sum(l => l.Line.CreditAmt), lines.Sum(l => l.Line.PayAmt), closing);
            var first = group.First();
            statements.Add(new(first.CustomerId, first.CustomerName, first.CurrencyCode, amounts, aging, ordered));

            var baseRcpt = lines.Sum(l => l.BaseRcpt);
            var baseDc = lines.Sum(l => l.BaseDc);
            var baseCredit = lines.Sum(l => l.BaseCredit);
            baseTotal = baseTotal.Add(new(
                baseOpening, lines.Sum(l => l.Base), baseRcpt, baseDc, baseCredit, baseRcpt + baseDc + baseCredit, baseClosing));
        }

        return new(
            statements,
            [
                .. statements.GroupBy(s => s.CurrencyCode)
                    .OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => new CustomerStatementCurrencyTotal(
                        g.Key, g.Aggregate(CustomerStatementAmounts.Zero, (a, s) => a.Add(s.Amounts)))),
            ],
            baseTotal);
    }

    // SD-BR-801: the balance counts the receipt amount with its discount and the credit lines
    private static decimal Balance(ArAgingDocument document, IEnumerable<CustomerStatementClearing> clearings, DateOnly asOf) =>
        ArAgingReport.BalanceOf(document, clearings.Select(c => c.ToArClearing()), asOf);

    // A clearing line as the statement shows it: what it clears from the document, a Credit Memo's own applied amount negative
    private static CustomerStatementLine LineOf(ArAgingDocument document, CustomerStatementClearing c, DateOnly lineDt) => c.Kind switch
    {
        ArClearingKind.Receipt => new(CustomerStatementLineType.Receipt, lineDt, c.SourceNo ?? string.Empty, document.DnNo, null, 0, null,
            c.ClsAmt, c.DcAmt, 0, c.ClsAmt + c.DcAmt, 0, c.PayMethod, c.RefNo),
        ArClearingKind.CreditApplied => new(CustomerStatementLineType.CreditApplied, lineDt, c.SourceNo ?? string.Empty, document.DnNo,
            null, 0, null, 0, 0, c.ClsAmt + c.DcAmt, c.ClsAmt + c.DcAmt, 0, null, null),
        _ => new(CustomerStatementLineType.CreditUsed, lineDt, c.SourceNo ?? string.Empty, document.DnNo, null, 0, null, 0, 0,
            -(c.ClsAmt + c.DcAmt), -(c.ClsAmt + c.DcAmt), 0, null, null),
    };

    private static int Rank(string type)
    {
        for (var i = 0; i < CustomerStatementLineType.All.Count; i++)
        {
            if (CustomerStatementLineType.All[i] == type)
            {
                return i;
            }
        }
        return CustomerStatementLineType.All.Count;
    }

    // SD-BR-821: an amount of a document in the base currency is its stored base total in the share of that amount to its total
    private static decimal BaseOf(ArAgingDocument document, decimal amount, string baseCurrencyCode, IAmountRounder rounder) =>
        document.TotAmt == 0 || amount == 0
            ? 0
            : rounder.Round(document.TotBaseAmt * amount / document.TotAmt, baseCurrencyCode, RoundingMode.HalfUp);

    private static CustomerStatementAmounts Closing(decimal balance) => CustomerStatementAmounts.Zero with { ClosingAmt = balance };
}
