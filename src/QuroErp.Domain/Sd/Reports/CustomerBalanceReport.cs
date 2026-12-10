using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// A clearing line of a document with its own line date (SD-BR-801, SD-BR-257), the receipt's discount apart from its amount so the
/// customer balance detail can show both (SD-BR-805). DcAmt is 0 on a Credit Memo line.
/// </summary>
public sealed record CustomerBalanceClearing(long DocumentId, ArClearingKind Kind, DateOnly ClsDt, decimal ClsAmt, decimal DcAmt)
{
    /// <summary>The line as the as-of balance counts it: the amount plus the discount (SD-BR-801).</summary>
    public ArClearing ToArClearing() => new(DocumentId, Kind, ClsDt, ClsAmt + DcAmt);
}

/// <summary>
/// The amount columns of a document or total (SD-BR-805): the total, receipts, discounts, credit applied (a Credit Memo's own applied
/// amounts count negative, so total − receipts − discounts − credit is the balance) and the as-of balance.
/// </summary>
public sealed record CustomerBalanceAmounts(decimal TotAmt, decimal RcptAmt, decimal DcAmt, decimal CreditAmt, decimal BalAmt)
{
    public static CustomerBalanceAmounts Zero { get; } = new(0, 0, 0, 0, 0);

    public CustomerBalanceAmounts Add(CustomerBalanceAmounts o) =>
        new(TotAmt + o.TotAmt, RcptAmt + o.RcptAmt, DcAmt + o.DcAmt, CreditAmt + o.CreditAmt, BalAmt + o.BalAmt);
}

/// <summary>A customer of one currency with its as-of balance (SD-BR-805, SD-BR-821), amounts in that currency.</summary>
public sealed record CustomerBalanceCustomer(long CustomerId, string CustomerName, string CurrencyCode, CustomerBalanceAmounts Amounts);

/// <summary>A document of the detail with its amounts and the running balance of its customer and currency (SD-BR-805).</summary>
public sealed record CustomerBalanceDetail(
    long DocumentId, long CustomerId, string CustomerName, string Type, string DnNo, DateOnly DnDt, string CurrencyCode,
    CustomerBalanceAmounts Amounts, decimal CumAmt);

/// <summary>A currency's total of the shown rows (SD-BR-821).</summary>
public sealed record CustomerBalanceCurrencyTotal(string CurrencyCode, CustomerBalanceAmounts Amounts);

/// <summary>The report: its rows, a total per currency and the total in the base currency (SD-BR-821).</summary>
public sealed record CustomerBalanceResult<TRow>(
    IReadOnlyList<TRow> Rows, IReadOnlyList<CustomerBalanceCurrencyTotal> CurrencyTotals, CustomerBalanceAmounts BaseTotal);

/// <summary>Customer balance report and its detail (SD-BR-801, SD-BR-805, SD-BR-821).</summary>
public static class CustomerBalanceReport
{
    /// <summary>The most customer rows without a condition (spec field Rows).</summary>
    public const int DefaultRows = 200;

    /// <summary>The most customer rows of the query: 200 when not given or not a positive number.</summary>
    public static int RowsOf(int? rows) => rows is > 0 ? rows.Value : DefaultRows;

    /// <summary>
    /// SD-BR-805: a row per document currency and customer whose as-of balance (SD-BR-801) is not 0, by currency then customer name,
    /// at most maxRows rows. The totals are of the shown rows.
    /// </summary>
    public static CustomerBalanceResult<CustomerBalanceCustomer> Summarize(
        IEnumerable<ArAgingDocument> documents, IEnumerable<CustomerBalanceClearing> clearings, DateOnly asOf, int maxRows,
        string baseCurrencyCode, IAmountRounder rounder)
    {
        var customers = Open(documents, clearings, asOf, baseCurrencyCode, rounder)
            .GroupBy(d => (d.Document.CurrencyCode, d.Document.CustomerId))
            .Select(g => (g.Key, Name: g.First().Document.CustomerName, Documents: g.ToList(), Amounts: Sum(g.Select(d => d.Amounts))))
            .Where(c => c.Amounts.BalAmt != 0)
            .OrderBy(c => c.Key.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .ThenBy(c => c.Key.CustomerId)
            .Take(maxRows)
            .ToList();
        var shown = customers.SelectMany(c => c.Documents).ToList();
        return new(
            [.. customers.Select(c => new CustomerBalanceCustomer(c.Key.CustomerId, c.Name, c.Key.CurrencyCode, c.Amounts))],
            Totals(shown), Sum(shown.Select(d => d.BaseAmounts)));
    }

    /// <summary>
    /// SD-BR-805: the documents with an as-of balance (SD-BR-801) not 0, by currency, customer name, document date and number, each
    /// with the running balance of its customer and currency. Documents cleared after the as-of date still show.
    /// </summary>
    public static CustomerBalanceResult<CustomerBalanceDetail> Detail(
        IEnumerable<ArAgingDocument> documents, IEnumerable<CustomerBalanceClearing> clearings, DateOnly asOf, string baseCurrencyCode,
        IAmountRounder rounder)
    {
        var open = Open(documents, clearings, asOf, baseCurrencyCode, rounder);
        var rows = new List<CustomerBalanceDetail>();
        (string CurrencyCode, long CustomerId)? running = null;
        decimal cum = 0;
        foreach (var d in open
            .OrderBy(d => d.Document.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(d => d.Document.CustomerName, StringComparer.Ordinal)
            .ThenBy(d => d.Document.CustomerId)
            .ThenBy(d => d.Document.DnDt)
            .ThenBy(d => d.Document.DnNo, StringComparer.Ordinal)
            .ThenBy(d => d.Document.Id))
        {
            var key = (d.Document.CurrencyCode, d.Document.CustomerId);
            cum = running == key ? cum + d.Amounts.BalAmt : d.Amounts.BalAmt;
            running = key;
            rows.Add(new(d.Document.Id, d.Document.CustomerId, d.Document.CustomerName, d.Document.Type, d.Document.DnNo, d.Document.DnDt,
                d.Document.CurrencyCode, d.Amounts, cum));
        }
        return new(rows, Totals(open), Sum(open.Select(d => d.BaseAmounts)));
    }

    /// <summary>
    /// SD-BR-805: one document's amounts on the as-of date from its clearing lines dated on or before it (SD-BR-801). The balance is
    /// the one ArAgingReport.BalanceOf gives.
    /// </summary>
    public static CustomerBalanceAmounts AmountsOf(ArAgingDocument document, IEnumerable<CustomerBalanceClearing> clearings, DateOnly asOf)
    {
        var lines = clearings.Where(c => c.DocumentId == document.Id && c.ClsDt <= asOf).ToList();
        var receipts = lines.Where(c => c.Kind == ArClearingKind.Receipt).ToList();
        var credit = lines.Where(c => c.Kind != ArClearingKind.Receipt)
            .Sum(c => c.Kind == ArClearingKind.CreditUsed ? -(c.ClsAmt + c.DcAmt) : c.ClsAmt + c.DcAmt);
        var balance = ArAgingReport.BalanceOf(document, lines.Select(c => c.ToArClearing()), asOf);
        return new(document.TotAmt, receipts.Sum(c => c.ClsAmt), receipts.Sum(c => c.DcAmt), credit, balance);
    }

    private sealed record OpenDocument(ArAgingDocument Document, CustomerBalanceAmounts Amounts, CustomerBalanceAmounts BaseAmounts);

    // SD-BR-821: each base-currency amount is the document's stored base total in the share of that amount to its total
    private static List<OpenDocument> Open(
        IEnumerable<ArAgingDocument> documents, IEnumerable<CustomerBalanceClearing> clearings, DateOnly asOf, string baseCurrencyCode,
        IAmountRounder rounder)
    {
        var byDocument = clearings.ToLookup(c => c.DocumentId);
        var list = new List<OpenDocument>();
        foreach (var d in documents.Where(d => d.DnDt <= asOf))
        {
            var amounts = AmountsOf(d, byDocument[d.Id], asOf);
            if (amounts.BalAmt == 0)
            {
                continue;
            }
            decimal Base(decimal amount) =>
                d.TotAmt == 0 ? 0 : rounder.Round(d.TotBaseAmt * amount / d.TotAmt, baseCurrencyCode, RoundingMode.HalfUp);
            list.Add(new(d, amounts,
                new(d.TotBaseAmt, Base(amounts.RcptAmt), Base(amounts.DcAmt), Base(amounts.CreditAmt), Base(amounts.BalAmt))));
        }
        return list;
    }

    private static List<CustomerBalanceCurrencyTotal> Totals(IEnumerable<OpenDocument> open) =>
    [
        .. open.GroupBy(d => d.Document.CurrencyCode)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new CustomerBalanceCurrencyTotal(g.Key, Sum(g.Select(d => d.Amounts)))),
    ];

    private static CustomerBalanceAmounts Sum(IEnumerable<CustomerBalanceAmounts> amounts) =>
        amounts.Aggregate(CustomerBalanceAmounts.Zero, (a, b) => a.Add(b));
}
