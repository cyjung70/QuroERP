using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// An item line of an invoice or Credit Memo, not void, dated up to the report date: what the monthly average sales report reads
/// (SD-BR-951). A Credit Memo line keeps its qty and amounts negative. Class is the item's class (null for an item without one).
/// SupplyAmt and DnAmt are the line's supply amount and amount in the document currency.
/// </summary>
public sealed record MonthlyAverageSalesLine(
    DateOnly DnDt, long ItemId, string? ItemCd, string? ItemName, string? Class, decimal DnQty, decimal SupplyAmt, decimal DnAmt,
    string CurrencyCode, decimal ExchangeRate)
{
    /// <summary>
    /// The supply amount the report counts (SD-BR-981): a line stored before the supply amount existed (0 with an amount) counts
    /// its amount, as a line without VAT does.
    /// </summary>
    public decimal ReportSupplyAmt => SupplyAmt == 0 && DnAmt != 0 ? DnAmt : SupplyAmt;
}

/// <summary>
/// One row: an item class in the summary, an item in the detail (ItemId set). Qty and amounts of this year (January 1 to the report
/// date), the monthly average, and the last 14, 30, 60, 90 and 365 days. Amounts are in the base currency.
/// </summary>
public sealed record MonthlyAverageSalesRow(
    string? ItemClass, long? ItemId, string? ItemCd, string? ItemName, decimal ThisYearQty, decimal ThisYearAmt, decimal AvgQty,
    decimal AvgAmt, decimal Qty14, decimal Amt14, decimal Qty30, decimal Amt30, decimal Qty60, decimal Amt60, decimal Qty90,
    decimal Amt90, decimal Qty365, decimal Amt365);

/// <summary>Monthly average sales report and its detail (SD-BR-951, SD-BR-967, SD-BR-968, SD-BR-981).</summary>
public static class MonthlyAverageSalesReport
{
    /// <summary>The detail without an item class. Arg: field name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>Days of the longest window; also the most days the average counts (SD-BR-967).</summary>
    public const int YearDays = 365;

    /// <summary>Days of a month in the monthly average (SD-BR-967).</summary>
    public const int MonthDays = 30;

    /// <summary>The windows that end on the report date, in the order of their columns (2W, 1M, 2M, 3M, 1Y).</summary>
    public static IReadOnlyList<int> Windows { get; } = [14, 30, 60, 90, YearDays];

    /// <summary>
    /// The document dates the report reads for a report date: the earlier of January 1 of its year and the first day of its last
    /// 365 days, to the report date.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly reportDt)
    {
        var yearStart = new DateOnly(reportDt.Year, 1, 1);
        var windowStart = WindowStart(reportDt, YearDays);
        return (yearStart < windowStart ? yearStart : windowStart, reportDt);
    }

    /// <summary>The first day of the last <paramref name="days"/> days to the report date, both counted.</summary>
    public static DateOnly WindowStart(DateOnly reportDt, int days) => reportDt.AddDays(1 - days);

    /// <summary>
    /// SD-BR-967: the days the average counts = min(365, report date − first invoice date + 1); 0 without an invoice on or before
    /// the report date.
    /// </summary>
    public static int AverageDays(DateOnly reportDt, DateOnly? firstInvoiceDt) =>
        firstInvoiceDt is { } first && first <= reportDt ? Math.Min(YearDays, reportDt.DayNumber - first.DayNumber + 1) : 0;

    /// <summary>
    /// SD-BR-967, SD-BR-968: one row per item class (summary) or per item (detail). Each line's supply amount goes to the base
    /// currency at its document's rate (SD-BR-981) before it is added. The monthly average = the last 365 days ÷ the average days ×
    /// 30, qty rounded to <paramref name="qtyDecimals"/> and the amount to the base currency's decimals; 0 when the average days
    /// are 0. The summary is ordered by item class (lines without a class last), the detail by item code.
    /// </summary>
    public static IReadOnlyList<MonthlyAverageSalesRow> Build(
        IEnumerable<MonthlyAverageSalesLine> lines, DateOnly reportDt, DateOnly? firstInvoiceDt, bool detail, string baseCurrencyCode,
        IAmountRounder rounder, int qtyDecimals)
    {
        var days = AverageDays(reportDt, firstInvoiceDt);
        var yearStart = new DateOnly(reportDt.Year, 1, 1);
        var (from, to) = Period(reportDt);
        var counted = lines
            .Where(l => l.DnDt >= from && l.DnDt <= to)
            .Select(l => (Line: l, Amt: ExchangeRate.BaseAmount(l.ReportSupplyAmt, l.ExchangeRate, baseCurrencyCode, rounder)))
            .ToList();
        var groups = detail
            ? counted.GroupBy(x => (Class: x.Line.Class, ItemId: (long?)x.Line.ItemId))
            : counted.GroupBy(x => (Class: x.Line.Class, ItemId: (long?)null));

        var rows = groups.Select(g =>
        {
            var first = g.First().Line;
            (decimal Qty, decimal Amt) Sum(DateOnly from) =>
                (g.Where(x => x.Line.DnDt >= from).Sum(x => x.Line.DnQty), g.Where(x => x.Line.DnDt >= from).Sum(x => x.Amt));
            var year = Sum(yearStart);
            var windows = Windows.Select(w => Sum(WindowStart(reportDt, w))).ToList();
            var last = windows[^1];
            var avgQty = days == 0 ? 0m : Math.Round(last.Qty / days * MonthDays, qtyDecimals, MidpointRounding.AwayFromZero);
            var avgAmt = days == 0 ? 0m : rounder.Round(last.Amt / days * MonthDays, baseCurrencyCode);
            return new MonthlyAverageSalesRow(
                first.Class, g.Key.ItemId, detail ? first.ItemCd : null, detail ? first.ItemName : null, year.Qty, year.Amt, avgQty, avgAmt,
                windows[0].Qty, windows[0].Amt, windows[1].Qty, windows[1].Amt, windows[2].Qty, windows[2].Amt, windows[3].Qty,
                windows[3].Amt, windows[4].Qty, windows[4].Amt);
        });

        return detail
            ? [.. rows.OrderBy(r => r.ItemCd, StringComparer.Ordinal).ThenBy(r => r.ItemId)]
            : [.. rows.OrderBy(r => r.ItemClass is null).ThenBy(r => r.ItemClass, StringComparer.Ordinal)];
    }
}
