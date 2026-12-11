using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Mm.Reports;

/// <summary>
/// A supplier invoice or Debit Memo, not void, dated on or before the as-of date: what the AP aging report reads (MM-BR-971). A
/// Debit Memo (Type DM) keeps its amounts negative. TotBaseAmt is the total in the base currency as stored.
/// </summary>
public sealed record ApAgingDocument(
    long Id, long VendorId, string VendorName, string Type, string InvoiceNo, DateOnly InvoiceDt, DateOnly DueDt, decimal TotAmt,
    decimal TotBaseAmt, string CurrencyCode)
{
    public const string DebitMemoType = "DM";

    public bool IsDebitMemo => Type == DebitMemoType;
}

/// <summary>A payment line of a supplier invoice with its own line date (mm_ap_clear). Negative on a Debit Memo (MM-BR-954).</summary>
public sealed record ApClearing(long DocumentId, DateOnly ClsDt, decimal Amount);

/// <summary>The amount columns of a row or total: total, paid, as-of balance and the five aging buckets (MM-BR-972).</summary>
public sealed record ApAgingAmounts(
    decimal ApAmt, decimal ClosedAmt, decimal BalAmt, decimal CurAmt, decimal OneAmt, decimal TwoAmt, decimal ThreeAmt, decimal FourAmt)
{
    public static ApAgingAmounts Zero { get; } = new(0, 0, 0, 0, 0, 0, 0, 0);

    public ApAgingAmounts Add(ApAgingAmounts o) => new(
        ApAmt + o.ApAmt, ClosedAmt + o.ClosedAmt, BalAmt + o.BalAmt, CurAmt + o.CurAmt, OneAmt + o.OneAmt, TwoAmt + o.TwoAmt,
        ThreeAmt + o.ThreeAmt, FourAmt + o.FourAmt);

    /// <summary>One document's amounts: its balance in the bucket of its age.</summary>
    public static ApAgingAmounts Of(decimal apAmt, decimal balAmt, int bucket) => new(
        apAmt, apAmt - balAmt, balAmt, bucket == 0 ? balAmt : 0, bucket == 1 ? balAmt : 0, bucket == 2 ? balAmt : 0,
        bucket == 3 ? balAmt : 0, bucket == 4 ? balAmt : 0);
}

/// <summary>A vendor of one currency (MM-BR-973, MM-BR-981), amounts in that currency.</summary>
public sealed record ApAgingVendor(long VendorId, string VendorName, string CurrencyCode, ApAgingAmounts Amounts);

/// <summary>A currency's total of the rows (MM-BR-981).</summary>
public sealed record ApAgingCurrencyTotal(string CurrencyCode, ApAgingAmounts Amounts);

/// <summary>The report: its rows, a total per currency and the total in the base currency (MM-BR-981).</summary>
public sealed record ApAgingResult(IReadOnlyList<ApAgingVendor> Rows, IReadOnlyList<ApAgingCurrencyTotal> CurrencyTotals, ApAgingAmounts BaseTotal);

/// <summary>AP aging report (MM-BR-971, MM-BR-972, MM-BR-973, MM-BR-981).</summary>
public static class ApAgingReport
{
    // MM-BR-972: the bucket days are those of the AR aging report (SD-BR-802)
    public const int DefaultDays = 30;
    public const int MinDays = 1;
    public const int MaxDays = 365;

    /// <summary>The bucket days are not a whole number from 1 to 365: the AR aging report's message (SD-BR-802, MM-BR-972).</summary>
    public const string DaysOutOfRangeCode = "SD-E-802";

    /// <summary>MM-BR-972: the bucket days of the query, 30 when not given; null when out of range.</summary>
    public static int? DaysOf(int? days)
    {
        var n = days ?? DefaultDays;
        return n is >= MinDays and <= MaxDays ? n : null;
    }

    /// <summary>MM-BR-972: the age is the as-of date less the due date, for an invoice and a Debit Memo alike.</summary>
    public static int AgeOf(ApAgingDocument document, DateOnly asOf) => asOf.DayNumber - document.DueDt.DayNumber;

    /// <summary>MM-BR-972: 0 Current (0 days or less), 1 for 1–N, 2 for N+1–2N, 3 for 2N+1–3N, 4 over 3N.</summary>
    public static int BucketOf(int age, int days) => age <= 0 ? 0 : age <= days ? 1 : age <= 2 * days ? 2 : age <= 3 * days ? 3 : 4;

    /// <summary>MM-BR-971: total − the payment lines dated on or before the as-of date.</summary>
    public static decimal BalanceOf(ApAgingDocument document, IEnumerable<ApClearing> clearings, DateOnly asOf) =>
        document.TotAmt - clearings.Where(c => c.DocumentId == document.Id && c.ClsDt <= asOf).Sum(c => c.Amount);

    /// <summary>
    /// MM-BR-973, MM-BR-981: per currency and vendor, by currency then vendor name; documents with a 0 balance on the as-of date
    /// are left out. A document's base-currency balance is its stored base total in the share of its balance to its total.
    /// </summary>
    public static ApAgingResult Summarize(
        IEnumerable<ApAgingDocument> documents, IEnumerable<ApClearing> clearings, DateOnly asOf, int days, string baseCurrencyCode,
        IAmountRounder rounder)
    {
        var byDocument = clearings.ToLookup(c => c.DocumentId);
        var open = new List<(ApAgingDocument Document, ApAgingAmounts Amounts, ApAgingAmounts BaseAmounts)>();
        foreach (var d in documents.Where(d => d.InvoiceDt <= asOf))
        {
            var balance = BalanceOf(d, byDocument[d.Id], asOf);
            if (balance == 0)
            {
                continue;
            }
            var bucket = BucketOf(AgeOf(d, asOf), days);
            var baseBalance = d.TotAmt == 0
                ? 0
                : rounder.Round(d.TotBaseAmt * balance / d.TotAmt, baseCurrencyCode, RoundingMode.HalfUp);
            open.Add((d, ApAgingAmounts.Of(d.TotAmt, balance, bucket), ApAgingAmounts.Of(d.TotBaseAmt, baseBalance, bucket)));
        }

        var rows = open
            .GroupBy(d => (d.Document.CurrencyCode, d.Document.VendorId))
            .Select(g => new ApAgingVendor(g.Key.VendorId, g.First().Document.VendorName, g.Key.CurrencyCode, Sum(g.Select(d => d.Amounts))))
            .OrderBy(r => r.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(r => r.VendorName, StringComparer.Ordinal)
            .ThenBy(r => r.VendorId)
            .ToList();
        var totals = open
            .GroupBy(d => d.Document.CurrencyCode)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new ApAgingCurrencyTotal(g.Key, Sum(g.Select(d => d.Amounts))))
            .ToList();
        return new(rows, totals, Sum(open.Select(d => d.BaseAmounts)));
    }

    private static ApAgingAmounts Sum(IEnumerable<ApAgingAmounts> amounts) => amounts.Aggregate(ApAgingAmounts.Zero, (a, b) => a.Add(b));
}
