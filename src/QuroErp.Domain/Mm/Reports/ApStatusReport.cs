using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Mm.Reports;

/// <summary>
/// A supplier invoice or Debit Memo, not void, dated on or before the as-of date: what the AP status report reads (MM-BR-971). A
/// Debit Memo (Type DM) keeps its amounts negative. RefNo is the vendor's invoice number. TotBaseAmt is the total in the base
/// currency as stored.
/// </summary>
public sealed record ApStatusDocument(
    long Id, long VendorId, string VendorName, string Type, string InvoiceNo, string RefNo, DateOnly InvoiceDt, DateOnly DueDt,
    decimal TotAmt, decimal TotBaseAmt, string CurrencyCode)
{
    public const string DebitMemoType = "DM";

    public bool IsDebitMemo => Type == DebitMemoType;
}

/// <summary>A payment line of a supplier invoice with its own line date (mm_ap_clear). Negative on a Debit Memo (MM-BR-954).</summary>
public sealed record ApStatusClearing(long DocumentId, DateOnly ClsDt, decimal Amount);

/// <summary>
/// A document with a balance on the as-of date (MM-BR-974): its aging bucket (0 Current, 1 for 1–N, 2 for N+1–2N, 3 for 2N+1–3N,
/// 4 over 3N), its age in days from the due date, its total and as-of balance in its own currency.
/// </summary>
public sealed record ApStatusLine(
    long DocumentId, int Bucket, string Type, DateOnly InvoiceDt, string InvoiceNo, long VendorId, string VendorName, string RefNo,
    DateOnly DueDt, int Aging, string CurrencyCode, decimal TotAmt, decimal BalAmt);

/// <summary>The total and as-of balance of a currency or of the base currency (MM-BR-981).</summary>
public sealed record ApStatusTotal(string CurrencyCode, decimal TotAmt, decimal BalAmt);

/// <summary>The report: its lines, a total per currency and the total in the base currency (MM-BR-981).</summary>
public sealed record ApStatusResult(IReadOnlyList<ApStatusLine> Rows, IReadOnlyList<ApStatusTotal> CurrencyTotals, ApStatusTotal BaseTotal);

/// <summary>AP status report (MM-BR-971, MM-BR-972, MM-BR-974, MM-BR-981).</summary>
public static class ApStatusReport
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
    public static int AgeOf(ApStatusDocument document, DateOnly asOf) => asOf.DayNumber - document.DueDt.DayNumber;

    /// <summary>MM-BR-972: 0 Current (0 days or less), 1 for 1–N, 2 for N+1–2N, 3 for 2N+1–3N, 4 over 3N.</summary>
    public static int BucketOf(int age, int days) => age <= 0 ? 0 : age <= days ? 1 : age <= 2 * days ? 2 : age <= 3 * days ? 3 : 4;

    /// <summary>MM-BR-971: total − the payment lines dated on or before the as-of date.</summary>
    public static decimal BalanceOf(ApStatusDocument document, IEnumerable<ApStatusClearing> clearings, DateOnly asOf) =>
        document.TotAmt - clearings.Where(c => c.DocumentId == document.Id && c.ClsDt <= asOf).Sum(c => c.Amount);

    /// <summary>
    /// MM-BR-974, MM-BR-981: the documents with a balance on the as-of date, by currency, then age (Current first), vendor name,
    /// invoice date and number. Each currency is totalled; a document's base-currency balance is its stored base total in the share
    /// of its balance to its total.
    /// </summary>
    public static ApStatusResult Lines(
        IEnumerable<ApStatusDocument> documents, IEnumerable<ApStatusClearing> clearings, DateOnly asOf, int days, string baseCurrencyCode,
        IAmountRounder rounder)
    {
        var byDocument = clearings.ToLookup(c => c.DocumentId);
        var open = new List<(ApStatusLine Line, decimal BaseTot, decimal BaseBal)>();
        foreach (var d in documents.Where(d => d.InvoiceDt <= asOf))
        {
            var balance = BalanceOf(d, byDocument[d.Id], asOf);
            if (balance == 0)
            {
                continue;
            }
            var age = AgeOf(d, asOf);
            var baseBalance = d.TotAmt == 0
                ? 0
                : rounder.Round(d.TotBaseAmt * balance / d.TotAmt, baseCurrencyCode, RoundingMode.HalfUp);
            open.Add((new ApStatusLine(
                d.Id, BucketOf(age, days), d.Type, d.InvoiceDt, d.InvoiceNo, d.VendorId, d.VendorName, d.RefNo, d.DueDt, age,
                d.CurrencyCode, d.TotAmt, balance), d.TotBaseAmt, baseBalance));
        }

        var rows = open
            .Select(o => o.Line)
            .OrderBy(l => l.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(l => l.Aging)
            .ThenBy(l => l.VendorName, StringComparer.Ordinal)
            .ThenBy(l => l.VendorId)
            .ThenBy(l => l.InvoiceDt)
            .ThenBy(l => l.InvoiceNo, StringComparer.Ordinal)
            .ThenBy(l => l.DocumentId)
            .ToList();
        var totals = open
            .GroupBy(o => o.Line.CurrencyCode)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new ApStatusTotal(g.Key, g.Sum(o => o.Line.TotAmt), g.Sum(o => o.Line.BalAmt)))
            .ToList();
        return new(rows, totals, new ApStatusTotal(baseCurrencyCode, open.Sum(o => o.BaseTot), open.Sum(o => o.BaseBal)));
    }
}
