using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// An invoice or Credit Memo of one customer, not void, with its current balance (BalAmt, SD-BR-308): what the open balance report
/// reads (SD-BR-809). A Credit Memo (Type CM) keeps its amounts negative. TotBaseAmt is the total in the base currency as stored.
/// </summary>
public sealed record OpenBalanceInvoice(
    long Id, string Type, string DnNo, DateOnly DnDt, decimal TotAmt, decimal TotBaseAmt, decimal BalAmt, string CurrencyCode)
{
    public const string CreditMemoType = "CM";

    public bool IsCreditMemo => Type == CreditMemoType;
}

/// <summary>
/// A clearing line of a document (SD-BR-809): a receipt line with its applied amount and discount, a Credit Memo applied to the
/// invoice, or the Credit Memo's own applied amount (ArClearingKind). DcAmt is 0 for a credit line.
/// </summary>
public sealed record OpenBalanceClearing(long DocumentId, ArClearingKind Kind, decimal Amount, decimal DcAmt);

/// <summary>
/// The amount columns of a row or total (SD-BR-809): the document total, receipts (payment), receipt discounts, applied credit and the
/// current balance. For an invoice the applied credit is the Credit Memos applied to it; for a Credit Memo it is its own applied
/// amount, negative, so that total − payment − discount − applied credit is the balance in both.
/// </summary>
public sealed record OpenBalanceAmounts(decimal TotAmt, decimal PayAmt, decimal DcAmt, decimal CreditAmt, decimal BalAmt)
{
    public static OpenBalanceAmounts Zero { get; } = new(0, 0, 0, 0, 0);

    public OpenBalanceAmounts Add(OpenBalanceAmounts o) =>
        new(TotAmt + o.TotAmt, PayAmt + o.PayAmt, DcAmt + o.DcAmt, CreditAmt + o.CreditAmt, BalAmt + o.BalAmt);
}

/// <summary>A document of the report with a current balance (SD-BR-809), amounts in its currency.</summary>
public sealed record OpenBalanceRow(long DocumentId, string Type, string DnNo, DateOnly DnDt, string CurrencyCode, OpenBalanceAmounts Amounts);

/// <summary>A currency's total of the rows (SD-BR-821).</summary>
public sealed record OpenBalanceCurrencyTotal(string CurrencyCode, OpenBalanceAmounts Amounts);

/// <summary>The report: its rows, a total per currency and the total in the base currency (SD-BR-809, SD-BR-821).</summary>
public sealed record OpenBalanceResult(
    IReadOnlyList<OpenBalanceRow> Rows, IReadOnlyList<OpenBalanceCurrencyTotal> CurrencyTotals, OpenBalanceAmounts BaseTotal);

/// <summary>Open balance report of one customer (SD-BR-809, SD-BR-821).</summary>
public static class OpenBalanceReport
{
    /// <summary>
    /// SD-BR-809: the documents whose current balance is not 0, by currency (SD-BR-821), document date and number, with the receipts,
    /// discounts and applied credit of their clearing lines. The balance sum per currency is the customer's AR balance of that
    /// currency (SD-BR-308). SD-BR-821: each base-currency amount is the stored base total in the share of that amount to the total.
    /// </summary>
    public static OpenBalanceResult Build(
        IEnumerable<OpenBalanceInvoice> documents, IEnumerable<OpenBalanceClearing> clearings, string baseCurrencyCode,
        IAmountRounder rounder)
    {
        var byDocument = clearings.ToLookup(c => c.DocumentId);
        var open = documents
            .Where(d => d.BalAmt != 0)
            .OrderBy(d => d.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(d => d.DnDt)
            .ThenBy(d => d.DnNo, StringComparer.Ordinal)
            .ThenBy(d => d.Id)
            .Select(d => (Document: d, Amounts: AmountsOf(d, byDocument[d.Id])))
            .ToList();

        var rows = open
            .Select(o => new OpenBalanceRow(o.Document.Id, o.Document.Type, o.Document.DnNo, o.Document.DnDt, o.Document.CurrencyCode, o.Amounts))
            .ToList();
        var totals = open
            .GroupBy(o => o.Document.CurrencyCode)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new OpenBalanceCurrencyTotal(g.Key, Sum(g.Select(o => o.Amounts))))
            .ToList();
        var baseTotal = Sum(open.Select(o => BaseOf(o.Document, o.Amounts, baseCurrencyCode, rounder)));
        return new(rows, totals, baseTotal);
    }

    /// <summary>SD-BR-809: the columns of one document from its clearing lines; the balance is the stored current balance.</summary>
    public static OpenBalanceAmounts AmountsOf(OpenBalanceInvoice document, IEnumerable<OpenBalanceClearing> clearings)
    {
        var mine = clearings.Where(c => c.DocumentId == document.Id).ToList();
        var receipts = mine.Where(c => c.Kind == ArClearingKind.Receipt).ToList();
        var credit = mine.Where(c => c.Kind == ArClearingKind.CreditApplied).Sum(c => c.Amount)
            - mine.Where(c => c.Kind == ArClearingKind.CreditUsed).Sum(c => c.Amount);
        return new(document.TotAmt, receipts.Sum(c => c.Amount), receipts.Sum(c => c.DcAmt), credit, document.BalAmt);
    }

    // SD-BR-821: the stored base total, and every other column in its share of the document total
    private static OpenBalanceAmounts BaseOf(OpenBalanceInvoice d, OpenBalanceAmounts a, string baseCurrencyCode, IAmountRounder rounder)
    {
        decimal Share(decimal amount) =>
            d.TotAmt == 0 ? 0 : rounder.Round(d.TotBaseAmt * amount / d.TotAmt, baseCurrencyCode, RoundingMode.HalfUp);
        return new(d.TotBaseAmt, Share(a.PayAmt), Share(a.DcAmt), Share(a.CreditAmt), Share(a.BalAmt));
    }

    private static OpenBalanceAmounts Sum(IEnumerable<OpenBalanceAmounts> amounts) =>
        amounts.Aggregate(OpenBalanceAmounts.Zero, (a, b) => a.Add(b));
}
