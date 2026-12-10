using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// An invoice or Credit Memo with a balance on the as-of date (SD-BR-804): its aging bucket (0 Current, 1 for 1–N, 2 for N+1–2N,
/// 3 for 2N+1–3N, 4 over 3N), its age in days (SD-BR-802), its total and as-of balance in its own currency. A Credit Memo (Type CM)
/// keeps its amounts negative.
/// </summary>
public sealed record ArStatusLine(
    long DocumentId, int Bucket, string Type, DateOnly DnDt, string DnNo, long CustomerId, string CustomerName, DateOnly? DueDt,
    int Aging, string CurrencyCode, decimal TotAmt, decimal BalAmt);

/// <summary>The total and as-of balance of a currency or of the base currency (SD-BR-821).</summary>
public sealed record ArStatusTotal(string CurrencyCode, decimal TotAmt, decimal BalAmt);

/// <summary>The report: its lines, a total per currency and the total in the base currency (SD-BR-821).</summary>
public sealed record ArStatusResult(IReadOnlyList<ArStatusLine> Rows, IReadOnlyList<ArStatusTotal> CurrencyTotals, ArStatusTotal BaseTotal);

/// <summary>AR status report (SD-BR-801, SD-BR-802, SD-BR-804, SD-BR-821), read the same way as the AR aging report.</summary>
public static class ArStatusReport
{
    /// <summary>
    /// SD-BR-804, SD-BR-821: the documents with a balance on the as-of date (SD-BR-801), by currency, then bucket, age, customer
    /// name, document date and number. Each currency is totalled; a document's base-currency balance is its stored base total in the
    /// share of its balance to its total, as in the AR aging report.
    /// </summary>
    public static ArStatusResult Lines(
        IEnumerable<ArAgingDocument> documents, IEnumerable<ArClearing> clearings, DateOnly asOf, int days, string baseCurrencyCode,
        IAmountRounder rounder)
    {
        var detail = ArAgingReport.Detail(documents, clearings, asOf, days, baseCurrencyCode, rounder);
        var rows = detail.Rows
            .Select(d => new ArStatusLine(
                d.DocumentId, ArAgingReport.BucketOf(d.Days, days), d.Type, d.DnDt, d.DnNo, d.CustomerId, d.CustomerName, d.DueDt, d.Days,
                d.CurrencyCode, d.Amounts.ArAmt, d.Amounts.BalAmt))
            .OrderBy(l => l.CurrencyCode, StringComparer.Ordinal)
            .ThenBy(l => l.Bucket)
            .ThenBy(l => l.Aging)
            .ThenBy(l => l.CustomerName, StringComparer.Ordinal)
            .ThenBy(l => l.CustomerId)
            .ThenBy(l => l.DnDt)
            .ThenBy(l => l.DnNo, StringComparer.Ordinal)
            .ThenBy(l => l.DocumentId)
            .ToList();
        return new(
            rows,
            [.. detail.CurrencyTotals.Select(t => new ArStatusTotal(t.CurrencyCode, t.Amounts.ArAmt, t.Amounts.BalAmt))],
            new ArStatusTotal(baseCurrencyCode, detail.BaseTotal.ArAmt, detail.BaseTotal.BalAmt));
    }
}
