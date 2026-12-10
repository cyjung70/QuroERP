namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// A document of a customer as stored: what the customer transaction report reads (SD-BR-808). Each amount is null where the
/// type has no such column: a sales order has SoAmt; an invoice or Credit Memo has InvoiceAmt and BalAmt (its current balance);
/// a receipt has PaymentAmt (its applied total), ApplyCreditAmt (the Credit Memos applied from the receipt screen to its
/// invoices) and DcAmt (its discount). IsVoid marks a void invoice.
/// </summary>
public sealed record CustomerTransaction(
    string TransType,
    long DocumentId,
    string TransNo,
    DateOnly TransDt,
    string CurrencyCode,
    decimal? SoAmt,
    decimal? InvoiceAmt,
    decimal? PaymentAmt,
    decimal? BalAmt,
    decimal? ApplyCreditAmt,
    decimal? DcAmt,
    bool IsVoid);

/// <summary>The document types of the customer transaction report (SD-BR-808).</summary>
public static class CustomerTransactionType
{
    /// <summary>Sales order.</summary>
    public const string SalesOrder = "SO";

    /// <summary>Sales invoice (type IV); a void one shows 0.</summary>
    public const string Invoice = "IV";

    /// <summary>Credit Memo (type CM), shown negative.</summary>
    public const string CreditMemo = "CM";

    /// <summary>Receipt (customer payment).</summary>
    public const string Receipt = "CR";

    /// <summary>Every type, in the order of the business flow.</summary>
    public static IReadOnlyList<string> All { get; } = [SalesOrder, Invoice, CreditMemo, Receipt];
}

/// <summary>Customer transaction report (SD-BR-808).</summary>
public static class CustomerTransactionReport
{
    /// <summary>Days before the end date where the default period starts (spec default sysdate-120).</summary>
    public const int DefaultDays = 120;

    /// <summary>
    /// The document date period, both days included. Without dates it is 120 days ago to today; a missing start is 120 days before
    /// the end, a missing end is today.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? today;
        return (from ?? end.AddDays(-DefaultDays), end);
    }

    /// <summary>
    /// SD-BR-808: the documents by date, oldest first; on one date in the order of the business flow (sales order, invoice, Credit
    /// Memo, receipt), then by number. A void invoice shows 0 as amount and balance. A Credit Memo's amount and balance are
    /// negative however they are stored.
    /// </summary>
    public static IReadOnlyList<CustomerTransaction> Order(IEnumerable<CustomerTransaction> documents) =>
    [
        .. documents
            .Select(Shown)
            .OrderBy(d => d.TransDt)
            .ThenBy(d => Rank(d.TransType))
            .ThenBy(d => d.TransNo, StringComparer.Ordinal)
            .ThenBy(d => d.DocumentId),
    ];

    private static CustomerTransaction Shown(CustomerTransaction d) => d switch
    {
        { IsVoid: true } when d.TransType is CustomerTransactionType.Invoice or CustomerTransactionType.CreditMemo =>
            d with { InvoiceAmt = 0m, BalAmt = 0m },
        { TransType: CustomerTransactionType.CreditMemo } =>
            d with { InvoiceAmt = -Math.Abs(d.InvoiceAmt ?? 0m), BalAmt = -Math.Abs(d.BalAmt ?? 0m) },
        _ => d,
    };

    private static int Rank(string type)
    {
        for (var i = 0; i < CustomerTransactionType.All.Count; i++)
        {
            if (CustomerTransactionType.All[i] == type)
            {
                return i;
            }
        }
        return CustomerTransactionType.All.Count;
    }
}
