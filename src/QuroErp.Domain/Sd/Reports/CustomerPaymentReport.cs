namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// An AR receipt the customer payment list reads (SD-BR-806). CustomerName is empty for a receipt without a customer. TotalAmt is
/// the header total in the receipt's currency.
/// </summary>
public sealed record CustomerPayment(
    long Id, long? CustomerId, string CustomerName, string ClsArNo, DateOnly ClsDt, string PayMethod, string? RefNo, string? Remarks,
    string CurrencyCode, decimal TotalAmt);

/// <summary>The receipts' total of a currency.</summary>
public sealed record CustomerPaymentTotal(string CurrencyCode, decimal TotalAmt);

/// <summary>The list: the receipts in report order and a total per currency.</summary>
public sealed record CustomerPaymentResult(IReadOnlyList<CustomerPayment> Rows, IReadOnlyList<CustomerPaymentTotal> CurrencyTotals);

/// <summary>Customer payment list (SD-BR-806).</summary>
public static class CustomerPaymentReport
{
    /// <summary>
    /// SD-BR-806, SD-UC-037: the receipt date period. Without dates it is this month; a missing start is the first day of the end's
    /// month, a missing end is the last day of the start's month.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today) =>
        (from ?? MonthStart(to ?? today), to ?? MonthStart(from ?? today).AddMonths(1).AddDays(-1));

    /// <summary>The first day of the month of the date.</summary>
    public static DateOnly MonthStart(DateOnly date) => new(date.Year, date.Month, 1);

    /// <summary>The customer name condition: the trimmed start of the name in upper case, or null for every customer.</summary>
    public static string? NamePrefixOf(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim().ToUpperInvariant();

    /// <summary>
    /// SD-BR-806: the receipts by customer (name, then id) and receipt number, with a total per currency of the receipt header
    /// totals.
    /// </summary>
    public static CustomerPaymentResult Lines(IEnumerable<CustomerPayment> payments)
    {
        var rows = payments
            .OrderBy(p => p.CustomerName, StringComparer.Ordinal)
            .ThenBy(p => p.CustomerId)
            .ThenBy(p => p.ClsArNo, StringComparer.Ordinal)
            .ThenBy(p => p.Id)
            .ToList();
        var totals = rows
            .GroupBy(p => p.CurrencyCode)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new CustomerPaymentTotal(g.Key, g.Sum(p => p.TotalAmt)))
            .ToList();
        return new(rows, totals);
    }
}
