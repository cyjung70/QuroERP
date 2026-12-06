using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// An invoice or Credit Memo, not void, dated on or before the as-of date: what the AR aging report reads (SD-BR-801). A Credit
/// Memo (Type CM) keeps its amounts negative. TotBaseAmt is the total in the base currency as stored.
/// </summary>
public sealed record ArAgingDocument(
    long Id, long CustomerId, string CustomerName, string Type, string DnNo, DateOnly DnDt, DateOnly? DueDt, decimal TotAmt,
    decimal TotBaseAmt, string CurrencyCode)
{
    public const string CreditMemoType = "CM";

    public bool IsCreditMemo => Type == CreditMemoType;
}

/// <summary>What a clearing line does to a document's balance (SD-BR-801).</summary>
public enum ArClearingKind
{
    /// <summary>A receipt line on the document: its amount plus discount lowers the balance.</summary>
    Receipt,

    /// <summary>A Credit Memo applied to the invoice: lowers the invoice's balance.</summary>
    CreditApplied,

    /// <summary>The Credit Memo's own amount applied to an invoice: raises the (negative) Credit Memo balance.</summary>
    CreditUsed,
}

/// <summary>A clearing line of a document with its own line date (SD-BR-257). Amount is the applied amount plus any discount.</summary>
public sealed record ArClearing(long DocumentId, ArClearingKind Kind, DateOnly ClsDt, decimal Amount);

/// <summary>The amount columns of a row or total: total, cleared, as-of balance and the five aging buckets (SD-BR-802).</summary>
public sealed record ArAgingAmounts(
    decimal ArAmt, decimal ClosedAmt, decimal BalAmt, decimal CurAmt, decimal OneAmt, decimal TwoAmt, decimal ThreeAmt, decimal FourAmt)
{
    public static ArAgingAmounts Zero { get; } = new(0, 0, 0, 0, 0, 0, 0, 0);

    public ArAgingAmounts Add(ArAgingAmounts o) => new(
        ArAmt + o.ArAmt, ClosedAmt + o.ClosedAmt, BalAmt + o.BalAmt, CurAmt + o.CurAmt, OneAmt + o.OneAmt, TwoAmt + o.TwoAmt,
        ThreeAmt + o.ThreeAmt, FourAmt + o.FourAmt);

    /// <summary>One document's amounts: its balance in the bucket of its age.</summary>
    public static ArAgingAmounts Of(decimal arAmt, decimal balAmt, int bucket) => new(
        arAmt, arAmt - balAmt, balAmt, bucket == 0 ? balAmt : 0, bucket == 1 ? balAmt : 0, bucket == 2 ? balAmt : 0,
        bucket == 3 ? balAmt : 0, bucket == 4 ? balAmt : 0);
}

/// <summary>A customer of one currency (SD-BR-803, SD-BR-821), amounts in that currency.</summary>
public sealed record ArAgingCustomer(long CustomerId, string CustomerName, string CurrencyCode, ArAgingAmounts Amounts);

/// <summary>A document of the detail with a balance on the as-of date; Days is the age (SD-BR-802, SD-BR-803).</summary>
public sealed record ArAgingDetail(
    long DocumentId, long CustomerId, string CustomerName, string Type, string DnNo, DateOnly DnDt, DateOnly? DueDt, int Days,
    string CurrencyCode, ArAgingAmounts Amounts);

/// <summary>A currency's total of the shown rows (SD-BR-821).</summary>
public sealed record ArAgingCurrencyTotal(string CurrencyCode, ArAgingAmounts Amounts);

/// <summary>The report: its rows, a total per currency and the total in the base currency (SD-BR-821).</summary>
public sealed record ArAgingResult<TRow>(
    IReadOnlyList<TRow> Rows, IReadOnlyList<ArAgingCurrencyTotal> CurrencyTotals, ArAgingAmounts BaseTotal);

/// <summary>AR aging report and its detail (SD-BR-801, SD-BR-802, SD-BR-803, SD-BR-821).</summary>
public static class ArAgingReport
{
    public const int DefaultDays = 30;
    public const int MinDays = 1;
    public const int MaxDays = 365;

    /// <summary>SD-E-802: the bucket days are not a whole number from 1 to 365.</summary>
    public const string DaysOutOfRangeCode = "SD-E-802";

    /// <summary>SD-BR-802: the bucket days of the query, 30 when not given; null when out of range.</summary>
    public static int? DaysOf(int? days)
    {
        var n = days ?? DefaultDays;
        return n is >= MinDays and <= MaxDays ? n : null;
    }

    /// <summary>SD-BR-802: an invoice ages from its due date (its document date without one), a Credit Memo from its document date.</summary>
    public static int AgeOf(ArAgingDocument document, DateOnly asOf)
    {
        var from = document.IsCreditMemo ? document.DnDt : document.DueDt ?? document.DnDt;
        return asOf.DayNumber - from.DayNumber;
    }

    /// <summary>SD-BR-802: 0 Current (0 days or less), 1 for 1–N, 2 for N+1–2N, 3 for 2N+1–3N, 4 over 3N.</summary>
    public static int BucketOf(int age, int days) => age <= 0 ? 0 : age <= days ? 1 : age <= 2 * days ? 2 : age <= 3 * days ? 3 : 4;

    /// <summary>
    /// SD-BR-801: total − receipts (amount + discount) − credits applied to the invoice + the Credit Memo's applied amounts, counting
    /// only clearing lines dated on or before the as-of date.
    /// </summary>
    public static decimal BalanceOf(ArAgingDocument document, IEnumerable<ArClearing> clearings, DateOnly asOf) =>
        document.TotAmt - clearings
            .Where(c => c.DocumentId == document.Id && c.ClsDt <= asOf)
            .Sum(c => c.Kind == ArClearingKind.CreditUsed ? -c.Amount : c.Amount);

    /// <summary>SD-BR-803, SD-BR-821: per currency and customer, by currency then customer name; documents with a 0 balance are left out.</summary>
    public static ArAgingResult<ArAgingCustomer> Summarize(
        IEnumerable<ArAgingDocument> documents, IEnumerable<ArClearing> clearings, DateOnly asOf, int days, string baseCurrencyCode,
        IAmountRounder rounder)
    {
        var open = Open(documents, clearings, asOf, days, baseCurrencyCode, rounder);
        var rows = open
            .GroupBy(d => (d.Document.CurrencyCode, d.Document.CustomerId))
            .Select(g => new ArAgingCustomer(
                g.Key.CustomerId, g.First().Document.CustomerName, g.Key.CurrencyCode, Sum(g.Select(d => d.Amounts))))
            .OrderBy(r => r.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(r => r.CustomerName, StringComparer.Ordinal)
            .ThenBy(r => r.CustomerId)
            .ToList();
        return new(rows, Totals(open), Sum(open.Select(d => d.BaseAmounts)));
    }

    /// <summary>
    /// SD-BR-803: the documents with a balance on the as-of date, by currency, customer name, document date and number.
    /// </summary>
    public static ArAgingResult<ArAgingDetail> Detail(
        IEnumerable<ArAgingDocument> documents, IEnumerable<ArClearing> clearings, DateOnly asOf, int days, string baseCurrencyCode,
        IAmountRounder rounder)
    {
        var open = Open(documents, clearings, asOf, days, baseCurrencyCode, rounder);
        var rows = open
            .OrderBy(d => d.Document.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(d => d.Document.CustomerName, StringComparer.Ordinal)
            .ThenBy(d => d.Document.CustomerId)
            .ThenBy(d => d.Document.DnDt)
            .ThenBy(d => d.Document.DnNo, StringComparer.Ordinal)
            .ThenBy(d => d.Document.Id)
            .Select(d => new ArAgingDetail(
                d.Document.Id, d.Document.CustomerId, d.Document.CustomerName, d.Document.Type, d.Document.DnNo, d.Document.DnDt,
                d.Document.DueDt, d.Age, d.Document.CurrencyCode, d.Amounts))
            .ToList();
        return new(rows, Totals(open), Sum(open.Select(d => d.BaseAmounts)));
    }

    private sealed record OpenDocument(ArAgingDocument Document, int Age, ArAgingAmounts Amounts, ArAgingAmounts BaseAmounts);

    // SD-BR-821: a document's base-currency balance is its stored base total in the share of its balance to its total
    private static List<OpenDocument> Open(
        IEnumerable<ArAgingDocument> documents, IEnumerable<ArClearing> clearings, DateOnly asOf, int days, string baseCurrencyCode,
        IAmountRounder rounder)
    {
        var byDocument = clearings.ToLookup(c => c.DocumentId);
        var list = new List<OpenDocument>();
        foreach (var d in documents.Where(d => d.DnDt <= asOf))
        {
            var balance = BalanceOf(d, byDocument[d.Id], asOf);
            if (balance == 0)
            {
                continue;
            }
            var age = AgeOf(d, asOf);
            var bucket = BucketOf(age, days);
            var baseBalance = d.TotAmt == 0
                ? 0
                : rounder.Round(d.TotBaseAmt * balance / d.TotAmt, baseCurrencyCode, RoundingMode.HalfUp);
            list.Add(new(d, age, ArAgingAmounts.Of(d.TotAmt, balance, bucket), ArAgingAmounts.Of(d.TotBaseAmt, baseBalance, bucket)));
        }
        return list;
    }

    private static List<ArAgingCurrencyTotal> Totals(IEnumerable<OpenDocument> open) =>
    [
        .. open.GroupBy(d => d.Document.CurrencyCode)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new ArAgingCurrencyTotal(g.Key, Sum(g.Select(d => d.Amounts)))),
    ];

    private static ArAgingAmounts Sum(IEnumerable<ArAgingAmounts> amounts) => amounts.Aggregate(ArAgingAmounts.Zero, (a, b) => a.Add(b));
}
