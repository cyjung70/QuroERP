namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// A document of one day as stored: what the daily report reads (SD-BR-810). The partner is the customer of an invoice, Credit Memo
/// or receipt and the vendor of a goods receipt or payment (0 and an empty name without one). The amount is the document total in its
/// currency: a Credit Memo's is negative.
/// </summary>
public sealed record DailyTransaction(
    string TransType, long DocumentId, string TransNo, long PartnerId, string PartnerName, string CurrencyCode, decimal Amount);

/// <summary>The document types of the daily report (SD-BR-810).</summary>
public static class DailyTransactionType
{
    /// <summary>Sales invoice (type IV).</summary>
    public const string Invoice = "IV";

    /// <summary>Credit Memo (type CM), negative.</summary>
    public const string CreditMemo = "CM";

    /// <summary>Goods receipt.</summary>
    public const string GoodsReceipt = "GR";

    /// <summary>AP payment.</summary>
    public const string Payment = "PY";

    /// <summary>AR receipt (customer payment).</summary>
    public const string Receipt = "CR";

    /// <summary>Every type, in the order the report lists them.</summary>
    public static IReadOnlyList<string> All { get; } = [Invoice, CreditMemo, GoodsReceipt, Payment, Receipt];
}

/// <summary>A customer's sales of the day in one currency (SD-BR-810): its invoices, its Credit Memos (negative) and their sum.</summary>
public sealed record DailySales(long CustomerId, string CustomerName, string CurrencyCode, decimal InvoiceAmt, decimal CreditMemoAmt)
{
    public decimal SalesAmt => InvoiceAmt + CreditMemoAmt;
}

/// <summary>Daily report (SD-UC-042, SD-BR-810).</summary>
public static class DailyReport
{
    /// <summary>
    /// SD-BR-810: the day's invoices, Credit Memos, goods receipts, payments and receipts, by type in that order, then number. Rows
    /// of another type are left out.
    /// </summary>
    public static IReadOnlyList<DailyTransaction> Rows(IEnumerable<DailyTransaction> transactions) =>
    [
        .. transactions
            .Where(t => DailyTransactionType.All.Contains(t.TransType))
            .OrderBy(t => Order(t.TransType))
            .ThenBy(t => t.TransNo, StringComparer.Ordinal)
            .ThenBy(t => t.DocumentId),
    ];

    /// <summary>
    /// SD-BR-810 (the printed report): the day's sales per customer and currency, the invoices and Credit Memos summed, by customer
    /// name and currency.
    /// </summary>
    public static IReadOnlyList<DailySales> SalesByCustomer(IEnumerable<DailyTransaction> transactions) =>
    [
        .. transactions
            .Where(t => t.TransType is DailyTransactionType.Invoice or DailyTransactionType.CreditMemo)
            .GroupBy(t => (t.PartnerId, t.CurrencyCode))
            .Select(g => new DailySales(
                g.Key.PartnerId, g.First().PartnerName, g.Key.CurrencyCode,
                g.Where(t => t.TransType == DailyTransactionType.Invoice).Sum(t => t.Amount),
                g.Where(t => t.TransType == DailyTransactionType.CreditMemo).Sum(t => t.Amount)))
            .OrderBy(s => s.CustomerName, StringComparer.Ordinal)
            .ThenBy(s => s.CustomerId)
            .ThenBy(s => s.CurrencyCode, StringComparer.Ordinal),
    ];

    /// <summary>SD-BR-810 (the printed report): the day's receipts, by number.</summary>
    public static IReadOnlyList<DailyTransaction> Receipts(IEnumerable<DailyTransaction> transactions) =>
        [.. Rows(transactions.Where(t => t.TransType == DailyTransactionType.Receipt))];

    private static int Order(string type)
    {
        for (var i = 0; i < DailyTransactionType.All.Count; i++)
        {
            if (DailyTransactionType.All[i] == type)
            {
                return i;
            }
        }
        return int.MaxValue;
    }
}
