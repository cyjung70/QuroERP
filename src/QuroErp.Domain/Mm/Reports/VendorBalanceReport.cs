using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Mm.Reports;

/// <summary>
/// A supplier invoice or Debit Memo (Type DM, negative amounts), not void, in the invoice date period: what the vendor balance
/// report reads (MM-BR-975, MM-BR-978). ClsAmt is the amount paid so far and BalAmt the current balance as stored (MM-BR-755).
/// TotBaseAmt is the total in the base currency as stored.
/// </summary>
public sealed record VendorBalanceDocument(
    long Id, long VendorId, string VendorName, string Type, string InvoiceNo, string RefNo, DateOnly InvoiceDt, DateOnly DueDt,
    decimal TotAmt, decimal ClsAmt, decimal BalAmt, decimal TotBaseAmt, string CurrencyCode)
{
    public const string DebitMemoType = "DM";

    public bool IsDebitMemo => Type == DebitMemoType;
}

/// <summary>The amount columns of a row or total: total, paid and current balance (MM-BR-975).</summary>
public sealed record VendorBalanceAmounts(decimal TotAmt, decimal ClsAmt, decimal BalAmt)
{
    public static VendorBalanceAmounts Zero { get; } = new(0, 0, 0);

    public VendorBalanceAmounts Add(VendorBalanceAmounts o) => new(TotAmt + o.TotAmt, ClsAmt + o.ClsAmt, BalAmt + o.BalAmt);
}

/// <summary>A vendor of one currency with the balance of its open supplier invoices in that currency (MM-BR-978, MM-BR-981).</summary>
public sealed record VendorBalanceVendor(long VendorId, string VendorName, string CurrencyCode, decimal BalAmt);

/// <summary>A supplier invoice of the detail with the vendor's running balance in its currency (MM-BR-975).</summary>
public sealed record VendorBalanceDetail(
    long DocumentId, long VendorId, string VendorName, string Type, DateOnly InvoiceDt, string InvoiceNo, string RefNo, DateOnly DueDt,
    string CurrencyCode, VendorBalanceAmounts Amounts, decimal RunAmt);

/// <summary>A currency's total of the shown rows (MM-BR-981).</summary>
public sealed record VendorBalanceCurrencyTotal(string CurrencyCode, VendorBalanceAmounts Amounts);

/// <summary>The report: its rows, a total per currency and the total in the base currency (MM-BR-981).</summary>
public sealed record VendorBalanceResult<TRow>(
    IReadOnlyList<TRow> Rows, IReadOnlyList<VendorBalanceCurrencyTotal> CurrencyTotals, VendorBalanceAmounts BaseTotal);

/// <summary>Vendor balance report and its detail (MM-BR-975, MM-BR-978, MM-BR-981).</summary>
public static class VendorBalanceReport
{
    /// <summary>MM-BR-978: the period is the last 120 days by default.</summary>
    public const int DefaultDays = 120;

    /// <summary>
    /// MM-BR-978, MM-UC-016-T02: the invoice date period of the query. Without an end date today; without a start date 120 days
    /// before the end.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? today;
        return (from ?? end.AddDays(-DefaultDays), end);
    }

    /// <summary>
    /// MM-BR-978, MM-BR-981: one row per currency and vendor with the balance of its supplier invoices whose current balance is not
    /// 0, by currency then vendor name. The amounts are the totals of the detail of the same conditions.
    /// </summary>
    public static VendorBalanceResult<VendorBalanceVendor> Summarize(
        IEnumerable<VendorBalanceDocument> documents, string baseCurrencyCode, IAmountRounder rounder)
    {
        var open = Open(documents, baseCurrencyCode, rounder);
        var rows = open
            .GroupBy(d => (d.Document.CurrencyCode, d.Document.VendorId))
            .Select(g => new VendorBalanceVendor(
                g.Key.VendorId, g.First().Document.VendorName, g.Key.CurrencyCode, g.Sum(d => d.Amounts.BalAmt)))
            .OrderBy(r => r.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(r => r.VendorName, StringComparer.Ordinal)
            .ThenBy(r => r.VendorId)
            .ToList();
        return new(rows, Totals(open), Sum(open.Select(d => d.BaseAmounts)));
    }

    /// <summary>
    /// MM-BR-975, MM-BR-981: the supplier invoices whose current balance is not 0 by currency, vendor name, invoice date and number,
    /// each with the vendor's running balance in that currency. A Debit Memo keeps its negative balance.
    /// </summary>
    public static VendorBalanceResult<VendorBalanceDetail> Detail(
        IEnumerable<VendorBalanceDocument> documents, string baseCurrencyCode, IAmountRounder rounder)
    {
        var open = Open(documents, baseCurrencyCode, rounder);
        var rows = new List<VendorBalanceDetail>();
        (string, long)? group = null;
        var run = 0m;
        foreach (var d in open
            .OrderBy(d => d.Document.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(d => d.Document.VendorName, StringComparer.Ordinal)
            .ThenBy(d => d.Document.VendorId)
            .ThenBy(d => d.Document.InvoiceDt)
            .ThenBy(d => d.Document.InvoiceNo, StringComparer.Ordinal)
            .ThenBy(d => d.Document.Id))
        {
            var key = (d.Document.CurrencyCode, d.Document.VendorId);
            if (group != key)
            {
                group = key;
                run = 0m;
            }
            run += d.Amounts.BalAmt;
            rows.Add(new(
                d.Document.Id, d.Document.VendorId, d.Document.VendorName, d.Document.Type, d.Document.InvoiceDt, d.Document.InvoiceNo,
                d.Document.RefNo, d.Document.DueDt, d.Document.CurrencyCode, d.Amounts, run));
        }
        return new(rows, Totals(open), Sum(open.Select(d => d.BaseAmounts)));
    }

    private sealed record OpenDocument(VendorBalanceDocument Document, VendorBalanceAmounts Amounts, VendorBalanceAmounts BaseAmounts);

    // MM-BR-981 (as SD-BR-821): a document's base-currency balance is its stored base total in the share of its balance to its total
    private static List<OpenDocument> Open(IEnumerable<VendorBalanceDocument> documents, string baseCurrencyCode, IAmountRounder rounder)
    {
        var list = new List<OpenDocument>();
        foreach (var d in documents.Where(d => d.BalAmt != 0))
        {
            var baseBalance = d.TotAmt == 0
                ? 0
                : rounder.Round(d.TotBaseAmt * d.BalAmt / d.TotAmt, baseCurrencyCode, RoundingMode.HalfUp);
            list.Add(new(d, new(d.TotAmt, d.ClsAmt, d.BalAmt), new(d.TotBaseAmt, d.TotBaseAmt - baseBalance, baseBalance)));
        }
        return list;
    }

    private static List<VendorBalanceCurrencyTotal> Totals(IEnumerable<OpenDocument> open) =>
    [
        .. open.GroupBy(d => d.Document.CurrencyCode)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new VendorBalanceCurrencyTotal(g.Key, Sum(g.Select(d => d.Amounts)))),
    ];

    private static VendorBalanceAmounts Sum(IEnumerable<VendorBalanceAmounts> amounts) =>
        amounts.Aggregate(VendorBalanceAmounts.Zero, (a, b) => a.Add(b));
}
