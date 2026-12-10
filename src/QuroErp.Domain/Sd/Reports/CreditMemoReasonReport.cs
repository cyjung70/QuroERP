using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// A Credit Memo, not void, as stored: what the Credit Memo reason report reads (SD-BR-964). R1 to R8 are the eight reason checks
/// (SD-BR-208). SupplyAmt and TotDnAmt are stored negative (SD-BR-215), in the document currency.
/// </summary>
public sealed record CreditMemoReasonMemo(
    long Id, long CustomerId, string CustomerName, bool R1, bool R2, bool R3, bool R4, bool R5, bool R6, bool R7, bool R8,
    decimal SupplyAmt, decimal TotDnAmt, string CurrencyCode, decimal ExchangeRate)
{
    /// <summary>The eight reason checks in order (SD-BR-208).</summary>
    public IReadOnlyList<bool> Reasons => [R1, R2, R3, R4, R5, R6, R7, R8];

    /// <summary>
    /// The supply amount the report counts (SD-BR-981): a Credit Memo stored before the supply amount existed (0 with a total)
    /// counts its total.
    /// </summary>
    public decimal ReportSupplyAmt => SupplyAmt == 0 && TotDnAmt != 0 ? TotDnAmt : SupplyAmt;
}

/// <summary>
/// One customer of the Credit Memo reason report: the number of its Credit Memos with each reason, in reason order, and their
/// supply amount shown positive, in the base currency.
/// </summary>
public sealed record CreditMemoReasonCustomer(long CustomerId, string CustomerName, IReadOnlyList<int> ReasonCounts, decimal CmAmt);

/// <summary>Credit Memo reason report (SD-BR-964, SD-BR-208, SD-BR-981).</summary>
public static class CreditMemoReasonReport
{
    /// <summary>The number of reasons a Credit Memo can have (SD-BR-208).</summary>
    public const int ReasonCount = 8;

    /// <summary>Days before the end date where the default period starts (SD-BR-964).</summary>
    public const int DefaultDays = 60;

    /// <summary>
    /// SD-BR-964: the Credit Memo date period. Without dates it is 60 days ago to today; a missing start is 60 days before the end,
    /// a missing end is today.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? today;
        return (from ?? end.AddDays(-DefaultDays), end);
    }

    /// <summary>
    /// SD-BR-964, SD-BR-981: per customer, by name, how many Credit Memos have each reason (a Credit Memo with several reasons counts
    /// for each, one without any for none) and the Credit Memos' supply amount in the base currency at each document's rate, shown
    /// positive. Every Credit Memo counts in the amount, with reasons or not.
    /// </summary>
    public static IReadOnlyList<CreditMemoReasonCustomer> Summarize(
        IEnumerable<CreditMemoReasonMemo> memos, string baseCurrencyCode, IAmountRounder rounder) =>
        [.. memos
            .GroupBy(m => m.CustomerId)
            .Select(g => new CreditMemoReasonCustomer(
                g.Key,
                g.First().CustomerName,
                [.. Enumerable.Range(0, ReasonCount).Select(i => g.Count(m => m.Reasons[i]))],
                -g.Sum(m => ExchangeRate.BaseAmount(m.ReportSupplyAmt, m.ExchangeRate, baseCurrencyCode, rounder, RoundingMode.HalfUp))))
            .OrderBy(c => c.CustomerName, StringComparer.Ordinal)
            .ThenBy(c => c.CustomerId)];
}
